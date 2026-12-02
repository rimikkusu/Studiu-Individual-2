using System.Net.Mail;

namespace Studiu_Individual_2;

internal static class Editors
{
    public static EntryForm Car(RentalDatabase database, Fleet fleet, Car? car)
    {
        var form = new EntryForm(car is null ? "Adauga masina" : "Editeaza masina");
        var make = form.AddText("Marca", car?.Make ?? "", 50);
        var model = form.AddText("Model", car?.Model ?? "", 50);
        var plate = form.AddText("Numar de inmatriculare", car?.Plate ?? "", 30);
        var category = form.AddChoice("Categorie", fleet.Categories.Select(x => new Choice<int>(x.Id, x.Name)),
            car?.CategoryId ?? 0);
        var rate = form.AddAmount("Tarif zilnic (lei)", car?.DailyRate ?? 0, 999_999_999);
        var service = form.AddCheck("Disponibil pentru inchiriere", car?.InService ?? true);
        form.Save = () => database.SaveCarAsync(new Car(car?.Id ?? 0,
            EntryForm.Selected<int>(category, "categoria"),
            EntryForm.Required(make, "marca"), EntryForm.Required(model, "modelul"),
            EntryForm.Required(plate, "numarul de inmatriculare").ToUpperInvariant(), rate.Value, service.Checked));
        return form;
    }

    public static EntryForm Category(RentalDatabase database, Category? category)
    {
        var form = new EntryForm(category is null ? "Adauga categorie" : "Editeaza categorie");
        var name = form.AddText("Denumire", category?.Name ?? "", 50);
        var description = form.AddText("Descriere", category?.Description ?? "", 2000, multiline: true);
        form.Save = () => database.SaveCategoryAsync(category?.Id ?? 0,
            EntryForm.Required(name, "denumirea categoriei"), EntryForm.TextValue(description));
        return form;
    }

    public static EntryForm Customer(RentalDatabase database, Customer? customer)
    {
        var form = new EntryForm(customer is null ? "Adauga client" : "Editeaza client");
        var name = form.AddText("Nume complet", customer?.Name ?? "", 100);
        var phone = form.AddText("Telefon", customer?.Phone ?? "", 30);
        var email = form.AddText("E-mail", customer?.Email ?? "", 100);
        form.Save = () =>
        {
            string address = EntryForm.Required(email, "adresa de e-mail");
            if (!MailAddress.TryCreate(address, out var parsed) || parsed.Address != address)
                throw new OperationException("Introduceti o adresa de e-mail valida.");

            return database.SaveCustomerAsync(new Customer(customer?.Id ?? 0,
                EntryForm.Required(name, "numele clientului"), EntryForm.Required(phone, "numarul de telefon"), address));
        };
        return form;
    }

    public static EntryForm Rental(RentalDatabase database, Fleet fleet, Rental? rental, Car? initialCar = null)
    {
        var form = new EntryForm(rental is null ? "Inchiriere noua" : $"Editeaza inchirierea #{rental.Id}",
            "Ziua returului nu se taxeaza.");
        var customers = fleet.Customers.Select(item => new Choice<int>(item.Id, item.Name));
        if (rental is null)
            customers = customers.Prepend(new Choice<int>(0, "Alege clientul"));
        var customer = form.AddChoice("Client", customers, rental?.CustomerId ?? 0);

        var cars = fleet.Cars.Where(item => item.InService || item.Id == rental?.CarId)
            .Select(item => new Choice<int>(item.Id, item.Display));
        int carId = rental?.CarId ?? initialCar?.Id ?? 0;
        if (carId == 0)
            cars = cars.Prepend(new Choice<int>(0, "Alege masina"));
        var car = form.AddChoice("Masina", cars, carId);
        var start = form.AddDate("Data preluarii", rental?.Start ?? fleet.Today);
        var end = form.AddDate("Data returului", rental?.End ?? fleet.Today.AddDays(1));
        var total = form.AddInformation("Total de plata", "");

        void UpdateTotal()
        {
            int days = (end.Value.Date - start.Value.Date).Days;
            if (car.SelectedItem is not Choice<int> { Value: > 0 } selected || days <= 0)
            {
                total.Text = "—";
                return;
            }

            var selectedCar = fleet.Car(selected.Value);
            bool historical = rental?.CarId == selectedCar.Id && rental.ContractRate is null;
            var dayRate = rental?.CarId == selectedCar.Id ? rental.ContractRate ?? selectedCar.DailyRate : selectedCar.DailyRate;
            string duration = days == 1 ? "1 zi" : $"{days} zile";
            total.Text = $"{Fleet.Money(days * dayRate)} pentru {duration}" + (historical ? " (estimat)" : "");
        }

        car.SelectedIndexChanged += (_, _) => UpdateTotal();
        start.ValueChanged += (_, _) =>
        {
            if (rental is null && start.Value.Date >= end.Value.Date && start.Value.Date < end.MaxDate.Date)
                end.Value = start.Value.Date.AddDays(1);
            UpdateTotal();
        };
        end.ValueChanged += (_, _) => UpdateTotal();
        UpdateTotal();
        form.Save = () =>
        {
            int selectedCustomer = EntryForm.Selected<int>(customer, "clientul");
            if (selectedCustomer == 0)
                throw new OperationException("Alege clientul.");
            int selectedCar = EntryForm.Selected<int>(car, "masina");
            if (selectedCar == 0)
                throw new OperationException("Alege masina.");

            return database.SaveRentalAsync(rental?.Id ?? 0, selectedCustomer, selectedCar,
                DateOnly.FromDateTime(start.Value), DateOnly.FromDateTime(end.Value));
        };
        return form;
    }

    public static EntryForm Payment(RentalDatabase database, Fleet fleet, Payment? payment)
    {
        var form = new EntryForm(payment is null ? "Inregistreaza plata" : $"Editeaza plata #{payment.Id}");
        var choices = fleet.Rentals.Where(r => payment is null ? !r.IsCancelled && fleet.Balance(r) > 0 : r.Id == payment.RentalId)
            .Select(r => new Choice<int>(r.Id, $"#{r.Id} · {fleet.Car(r.CarId).Name} · {fleet.Customer(r.CustomerId).Name}"));
        var rental = form.AddChoice("Inchiriere", choices, payment?.RentalId ?? 0);
        var amount = form.AddAmount("Suma (lei)", payment?.Amount ?? 0, decimal.MaxValue);
        var method = form.AddChoice("Metoda de plata",
            new[] { "CASH", "CARD", "TRANSFER", "ONLINE" }.Append(payment?.Method ?? "CASH").Distinct()
                .Select(x => new Choice<string>(x, Fleet.PaymentMethod(x))), payment?.Method ?? "CASH");
        var date = form.AddDate("Data incasarii", payment?.Date ?? fleet.Today);
        var balance = form.AddInformation("Sold disponibil", "");

        void UpdateBalance()
        {
            if (rental.SelectedItem is not Choice<int> selected)
            {
                balance.Text = "Nu exista inchirieri cu sold de incasat.";
                return;
            }

            var selectedRental = fleet.Rental(selected.Value);
            decimal available = Math.Max(0, fleet.Total(selectedRental) - fleet.Paid(selectedRental) + (payment?.Amount ?? 0));
            balance.Text = Fleet.Money(available) + (selectedRental.ContractRate is null ? " · estimat" : "");
        }

        rental.SelectedIndexChanged += (_, _) => UpdateBalance();
        UpdateBalance();
        form.Save = () => database.SavePaymentAsync(new Payment(payment?.Id ?? 0,
            EntryForm.Selected<int>(rental, "inchirierea"), amount.Value,
            EntryForm.Selected<string>(method, "metoda de plata"), DateOnly.FromDateTime(date.Value)));
        return form;
    }

    public static EntryForm User(RentalDatabase database, Staff session, Staff? account)
    {
        var form = new EntryForm(account is null ? "Adauga utilizator" : "Editeaza utilizator");
        var user = form.AddText("Nume de utilizator", account?.Username ?? "", 50);
        var role = form.AddChoice("Rol", new[] { new Choice<string>("OPERATOR", "Operator"),
            new Choice<string>("ADMIN", "Administrator") }, account?.Role ?? "OPERATOR");
        var password = account is null ? form.AddText("Parola initiala", "", 128, secret: true) : null;
        form.Save = () => database.SaveStaffAsync(session,
            new Staff(account?.Id ?? 0, EntryForm.Required(user, "numele de utilizator"),
                EntryForm.Selected<string>(role, "rolul")), password?.Text);
        return form;
    }

    public static bool Confirms(IWin32Window owner, string action, string record) =>
        MessageBox.Show(owner, Theme.DisplayText($"{action} {record}?"), "Inchirieri auto",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
}
