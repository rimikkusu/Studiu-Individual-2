using Npgsql;

namespace Studiu_Individual_2;

internal sealed class RentalDatabase : IDisposable
{
    private readonly NpgsqlDataSource source;

    public RentalDatabase(string connectionString)
    {
        var settings = ConnectionSettings.Parse(connectionString);
        source = NpgsqlDataSource.Create(settings.ConnectionString);
    }

    public void Dispose() => source.Dispose();

    public async Task<Staff?> SignInAsync(string username, string password)
    {
        await using var connection = await source.OpenConnectionAsync();
        var matches = await ReadAsync(connection, null, """
            SELECT id, username, rol, password_hash FROM public.utilizatori
            WHERE lower(username) = lower(@name)
            ORDER BY (username = @name) DESC, id LIMIT 1
            """, reader => (User: new Staff(reader.GetInt32(0), reader.GetString(1), reader.GetString(2)),
                Hash: reader.GetString(3)), ("name", username));
        if (matches.Count == 0)
            return null;

        var account = matches[0];
        return await Task.Run(() => Passwords.Matches(password, account.Hash)) ? account.User : null;
    }

    public async Task PrepareRentalRatesAsync()
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = Command(connection, null, """
            SELECT EXISTS (
                SELECT 1 FROM information_schema.columns
                WHERE table_schema = 'public' AND table_name = 'inchirieri' AND column_name = 'tarif_contract'
            )
            """);
        if (Equals(await command.ExecuteScalarAsync(), true))
            return;

        await InTransactionAsync(async (db, transaction) =>
        {
            await ExecuteAsync(db, transaction, "SET LOCAL lock_timeout = '5s'");
            await ExecuteAsync(db, transaction, """
                ALTER TABLE public.inchirieri ADD COLUMN IF NOT EXISTS tarif_contract numeric
                """);
        });
    }

    public async Task<Fleet> LoadAsync(Staff session)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead);
        await ExecuteAsync(connection, transaction, "SET TRANSACTION READ ONLY");

        var fleet = new Fleet();
        fleet.Categories.AddRange(await ReadAsync(connection, transaction, """
            SELECT id, denumire, coalesce(descriere, '') FROM public.categorii_auto ORDER BY denumire, id
            """, r => new Category(r.GetInt32(0), r.GetString(1), r.GetString(2))));
        fleet.Cars.AddRange(await ReadAsync(connection, transaction, """
            SELECT id, categorie_id, marca, model, numar_inmatriculare, pret_pe_zi, disponibil
            FROM public.automobile ORDER BY marca, model, numar_inmatriculare
            """, ReadCar));
        fleet.Customers.AddRange(await ReadAsync(connection, transaction, """
            SELECT id, nume, telefon, email FROM public.clienti ORDER BY nume, id
            """, r => new Customer(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3))));
        fleet.Rentals.AddRange(await ReadAsync(connection, transaction, """
            SELECT id, client_id, automobil_id, data_inceput, data_sfarsit, status, tarif_contract
            FROM public.inchirieri ORDER BY data_inceput DESC, id DESC
            """, ReadRental));
        fleet.Payments.AddRange(await ReadAsync(connection, transaction, """
            SELECT id, inchiriere_id, suma, metoda_plata, data_plata
            FROM public.plati ORDER BY data_plata DESC, id DESC
            """, r => new Payment(r.GetInt32(0), r.GetInt32(1), r.GetDecimal(2), r.GetString(3),
                r.GetFieldValue<DateOnly>(4))));
        if (session.IsAdmin)
            fleet.Staff.AddRange(await ReadAsync(connection, transaction, """
                SELECT id, username, rol FROM public.utilizatori ORDER BY username
                """, r => new Staff(r.GetInt32(0), r.GetString(1), r.GetString(2))));

        await transaction.CommitAsync();
        fleet.Index();
        return fleet;
    }

    public Task SaveCategoryAsync(int id, string name, string description) => WriteAsync(id == 0
        ? "INSERT INTO public.categorii_auto (denumire, descriere) VALUES (@name, nullif(@description, ''))"
        : "UPDATE public.categorii_auto SET denumire=@name, descriere=nullif(@description, '') WHERE id=@id",
        ("id", id), ("name", name), ("description", description));

    public Task SaveCarAsync(Car car) => WriteAsync(car.Id == 0
        ? """
          INSERT INTO public.automobile (categorie_id, marca, model, numar_inmatriculare, pret_pe_zi, disponibil)
          VALUES (@category, @make, @model, @plate, @rate, @service)
          """
        : """
          UPDATE public.automobile SET categorie_id=@category, marca=@make, model=@model,
              numar_inmatriculare=@plate, pret_pe_zi=@rate, disponibil=@service WHERE id=@id
          """, ("id", car.Id), ("category", car.CategoryId), ("make", car.Make), ("model", car.Model),
        ("plate", car.Plate), ("rate", car.DailyRate), ("service", car.InService));

    public Task SaveCustomerAsync(Customer customer) => WriteAsync(customer.Id == 0
        ? "INSERT INTO public.clienti (nume, telefon, email) VALUES (@name, @phone, @email)"
        : "UPDATE public.clienti SET nume=@name, telefon=@phone, email=@email WHERE id=@id",
        ("id", customer.Id), ("name", customer.Name), ("phone", customer.Phone), ("email", customer.Email));

    public Task DeleteCategoryAsync(int id) => WriteAsync("DELETE FROM public.categorii_auto WHERE id=@id", ("id", id));
    public Task DeleteCarAsync(int id) => WriteAsync("DELETE FROM public.automobile WHERE id=@id", ("id", id));
    public Task DeleteCustomerAsync(int id) => WriteAsync("DELETE FROM public.clienti WHERE id=@id", ("id", id));

    public Task SaveRentalAsync(int id, int customerId, int carId, DateOnly start, DateOnly end) =>
        InTransactionAsync(async (connection, transaction) =>
        {
            if (start >= end)
                throw new OperationException("Data returului trebuie sa fie dupa data preluarii.");

            Rental? previous = id == 0 ? null : await LockRentalAsync(connection, transaction, id);
            if (previous is not null && !previous.IsOpen)
                throw new OperationException("Doar inchirierile deschise pot fi editate.");

            bool changedSlot = previous is null || previous.CarId != carId ||
                previous.Start != start || previous.End != end;
            var car = (await ReadAsync(connection, transaction, """
                SELECT id, categorie_id, marca, model, numar_inmatriculare, pret_pe_zi, disponibil
                FROM public.automobile WHERE id IN (@car, @previous) ORDER BY id FOR UPDATE
                """, ReadCar, ("car", carId), ("previous", previous?.CarId ?? carId)))
                .FirstOrDefault(candidate => candidate.Id == carId);
            if (car is null)
                throw new OperationException("Automobilul selectat nu mai exista.");

            if (changedSlot)
            {
                if (!car.InService)
                    throw new OperationException("Automobilul selectat este indisponibil pentru inchiriere.");

                await using var conflict = Command(connection, transaction, """
                    SELECT EXISTS (
                        SELECT 1 FROM public.inchirieri
                        WHERE automobil_id=@car AND id<>@id AND status='ACTIVA'
                          AND ((data_inceput < @end AND data_sfarsit > @start)
                               OR (data_sfarsit < @today AND @end > @today))
                    )
                    """, ("car", carId), ("id", id), ("start", start), ("end", end),
                    ("today", DateOnly.FromDateTime(DateTime.Today)));
                if (Equals(await conflict.ExecuteScalarAsync(), true))
                    throw new OperationException("Automobilul are o inchiriere suprapusa sau un retur intarziat.");
            }

            decimal? rate = previous is not null && previous.CarId == carId ? previous.ContractRate : car.DailyRate;
            decimal total = Math.Round((rate ?? car.DailyRate) * (end.DayNumber - start.DayNumber), 2);
            if (previous is not null && changedSlot &&
                await PaidAsync(connection, transaction, id) > total)
                throw new OperationException("Perioada noua ar reduce totalul sub suma deja incasata.");

            await ExecuteAsync(connection, transaction, id == 0 ? """
                INSERT INTO public.inchirieri
                    (client_id, automobil_id, data_inceput, data_sfarsit, status, tarif_contract)
                VALUES (@customer, @car, @start, @end, 'ACTIVA', @rate)
                """ : """
                UPDATE public.inchirieri SET client_id=@customer, automobil_id=@car, data_inceput=@start,
                    data_sfarsit=@end, tarif_contract=@rate WHERE id=@id
                """, ("id", id), ("customer", customerId), ("car", carId), ("start", start), ("end", end),
                ("rate", rate is null ? new NpgsqlParameter("rate", NpgsqlTypes.NpgsqlDbType.Numeric)
                    { Value = DBNull.Value } : rate.Value));
        });

    public Task CloseRentalAsync(int id, bool cancel) =>
        InTransactionAsync(async (connection, transaction) =>
        {
            var rental = await LockRentalAsync(connection, transaction, id);
            if (!rental.IsOpen)
                throw new OperationException("Inchirierea a fost deja inchisa.");
            if (!cancel && rental.Start > DateOnly.FromDateTime(DateTime.Today))
                throw new OperationException("Returul se poate inregistra incepand cu ziua preluarii.");
            if (cancel && await PaidAsync(connection, transaction, id) > 0)
                throw new OperationException("Corectati incasarile existente inainte de a anula inchirierea.");

            await ExecuteAsync(connection, transaction, "UPDATE public.inchirieri SET status=@status WHERE id=@id",
                ("status", cancel ? "ANULATA" : "FINALIZATA"), ("id", id));
        });

    public Task DeleteRentalAsync(int id) => InTransactionAsync(async (connection, transaction) =>
    {
        var rental = await LockRentalAsync(connection, transaction, id);
        if (!rental.IsCancelled)
            throw new OperationException("Doar o inchiriere anulata poate fi stearsa.");
        await ExecuteAsync(connection, transaction, "DELETE FROM public.inchirieri WHERE id=@id", ("id", id));
    });

    public Task SavePaymentAsync(Payment payment) =>
        InTransactionAsync(async (connection, transaction) =>
        {
            var rental = await LockRentalAsync(connection, transaction, payment.RentalId);
            if (rental.IsCancelled)
                throw new OperationException("Inchirierea este anulata.");
            if (payment.Amount <= 0)
                throw new OperationException("Introduceti o suma mai mare decat zero.");
            if (payment.Date > DateOnly.FromDateTime(DateTime.Today))
                throw new OperationException("Data incasarii nu poate fi in viitor.");

            await using var rateCommand = Command(connection, transaction,
                "SELECT pret_pe_zi FROM public.automobile WHERE id=@id FOR SHARE", ("id", rental.CarId));
            decimal currentRate = (decimal)(await rateCommand.ExecuteScalarAsync())!;
            decimal total = Math.Round((rental.ContractRate ?? currentRate) *
                (rental.End.DayNumber - rental.Start.DayNumber), 2);
            decimal alreadyPaid = await PaidAsync(connection, transaction, rental.Id, payment.Id);
            decimal previousAmount = 0;
            if (payment.Id != 0)
            {
                await using var previous = Command(connection, transaction,
                    "SELECT suma FROM public.plati WHERE id=@id AND inchiriere_id=@rental FOR UPDATE",
                    ("id", payment.Id), ("rental", rental.Id));
                previousAmount = (decimal?)await previous.ExecuteScalarAsync()
                    ?? throw new OperationException("Plata selectata nu mai exista pentru aceasta inchiriere.");
            }
            if (payment.Amount > Math.Max(total - alreadyPaid, previousAmount))
                throw new OperationException("Suma depaseste soldul disponibil pentru aceasta inchiriere.");

            await ExecuteAsync(connection, transaction, payment.Id == 0
                ? "INSERT INTO public.plati (inchiriere_id, suma, metoda_plata, data_plata) VALUES (@rental, @amount, @method, @date)"
                : "UPDATE public.plati SET suma=@amount, metoda_plata=@method, data_plata=@date WHERE id=@id",
                ("id", payment.Id), ("rental", payment.RentalId), ("amount", payment.Amount),
                ("method", payment.Method), ("date", payment.Date));
        });

    public Task DeletePaymentAsync(Payment payment) => InTransactionAsync(async (connection, transaction) =>
    {
        await LockRentalAsync(connection, transaction, payment.RentalId);
        EnsureChanged(await ExecuteAsync(connection, transaction,
            "DELETE FROM public.plati WHERE id=@id AND inchiriere_id=@rental",
            ("id", payment.Id), ("rental", payment.RentalId)));
    });

    public async Task SaveStaffAsync(Staff session, Staff account, string? initialPassword)
    {
        var hash = account.Id == 0 ? await Task.Run(() => Passwords.Hash(initialPassword ?? "")) : null;

        await InTransactionAsync(async (connection, transaction) =>
        {
            await CheckStaffChangeAsync(connection, transaction, session, account.Id, account.Role);
            await using var duplicate = Command(connection, transaction,
                "SELECT EXISTS (SELECT 1 FROM public.utilizatori WHERE lower(username)=lower(@name) AND id<>@id)",
                ("name", account.Username), ("id", account.Id));
            if (Equals(await duplicate.ExecuteScalarAsync(), true))
                throw new OperationException("Acest nume de utilizator exista deja.");

            int changed = hash is not null
                ? await ExecuteAsync(connection, transaction, """
                    INSERT INTO public.utilizatori (username, password_hash, rol) VALUES (@name, @hash, @role)
                    """, ("name", account.Username), ("hash", hash), ("role", account.Role))
                : await ExecuteAsync(connection, transaction, """
                    UPDATE public.utilizatori SET username=@name, rol=@role WHERE id=@id
                    """, ("id", account.Id), ("name", account.Username), ("role", account.Role));
            EnsureChanged(changed);
        });
    }

    public Task DeleteStaffAsync(Staff session, int id) => InTransactionAsync(async (connection, transaction) =>
    {
        await CheckStaffChangeAsync(connection, transaction, session, id, null);
        EnsureChanged(await ExecuteAsync(connection, transaction, "DELETE FROM public.utilizatori WHERE id=@id", ("id", id)));
    });

    private static async Task CheckStaffChangeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Staff session, int id, string? role)
    {
        await ExecuteAsync(connection, transaction, "LOCK TABLE public.utilizatori IN SHARE ROW EXCLUSIVE MODE");
        await using var command = Command(connection, transaction,
            "SELECT rol FROM public.utilizatori WHERE id=@id", ("id", session.Id));
        if (!session.IsAdmin || !Equals(await command.ExecuteScalarAsync(), "ADMIN"))
            throw new OperationException("Aceasta operatiune este disponibila administratorilor.");
        if (session.Id == id && role != "ADMIN")
            throw new OperationException("Nu va puteti sterge contul sau retrage propriul rol de administrator.");
    }

    private static Car ReadCar(NpgsqlDataReader r) => new(r.GetInt32(0), r.GetInt32(1), r.GetString(2),
        r.GetString(3), r.GetString(4), r.GetDecimal(5), r.GetBoolean(6));

    private static Rental ReadRental(NpgsqlDataReader r) => new(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2),
        r.GetFieldValue<DateOnly>(3), r.GetFieldValue<DateOnly>(4), r.GetString(5),
        r.IsDBNull(6) ? null : r.GetDecimal(6));

    private static async Task<Rental> LockRentalAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, int id)
    {
        var found = await ReadAsync(connection, transaction, """
            SELECT id, client_id, automobil_id, data_inceput, data_sfarsit, status, tarif_contract
            FROM public.inchirieri WHERE id=@id FOR UPDATE
            """, ReadRental, ("id", id));
        return found.SingleOrDefault() ?? throw new OperationException("Inchirierea selectata nu mai exista.");
    }

    private static async Task<decimal> PaidAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        int rentalId, int except = 0)
    {
        await using var command = Command(connection, transaction,
            "SELECT coalesce(sum(suma), 0) FROM public.plati WHERE inchiriere_id=@id AND id<>@except",
            ("id", rentalId), ("except", except));
        return (decimal)(await command.ExecuteScalarAsync())!;
    }

    private async Task InTransactionAsync(Func<NpgsqlConnection, NpgsqlTransaction, Task> action)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await action(connection, transaction);
        await transaction.CommitAsync();
    }

    private async Task WriteAsync(string sql, params (string Name, object Value)[] args)
    {
        await using var connection = await source.OpenConnectionAsync();
        EnsureChanged(await ExecuteAsync(connection, null, sql, args));
    }

    private static void EnsureChanged(int count)
    {
        if (count == 0)
            throw new OperationException("Inregistrarea selectata nu mai exista.");
    }

    private static async Task<List<T>> ReadAsync<T>(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        string sql, Func<NpgsqlDataReader, T> read, params (string Name, object Value)[] args)
    {
        var result = new List<T>();
        await using var command = Command(connection, transaction, sql, args);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
            result.Add(read(reader));
        return result;
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        string sql, params (string Name, object Value)[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        return await command.ExecuteNonQueryAsync();
    }

    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        string sql, params (string Name, object Value)[] args)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in args)
        {
            if (value is NpgsqlParameter parameter)
                command.Parameters.Add(parameter);
            else
                command.Parameters.AddWithValue(name, value);
        }

        return command;
    }
}
