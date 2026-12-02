namespace Studiu_Individual_2;

internal enum RecordPage { Categories, Customers, Rentals, Payments, Users }
internal enum RentalFilter { All, Open, DueToday, Overdue, Reserved, Completed, Cancelled, BalanceDue }

public partial class RecordsForm : Form
{
    private RentalDatabase database = null!;
    private Staff session = null!;
    private Fleet fleet = null!;
    private RecordPage page;
    private bool busy;
    private bool drawing;

    internal bool Changed { get; private set; }

    public RecordsForm()
    {
        InitializeComponent();
        Theme.Window(this);
        heading.Font = Theme.Heading;
        selection.ForeColor = feedback.ForeColor = Theme.Muted;
        selection.Font = Theme.Strong;
        Theme.Input(search);
        Theme.Input(filter);
        Theme.Button(add, true);
        Theme.Button(complete);
        Theme.Button(cancelRental);
        Theme.Button(edit);
        Theme.Button(remove);
        Theme.Grid(grid);
    }

    internal RecordsForm(RecordPage page, RentalDatabase database, Staff session, Fleet fleet,
        RentalFilter rentalFilter = RentalFilter.All, string initialSearch = "", int? initialRentalId = null) : this()
    {
        this.page = page;
        this.database = database;
        this.session = session;
        this.fleet = fleet;
        BuildPage(rentalFilter);
        search.Text = Theme.DisplayText(initialSearch);
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.Control && e.KeyCode is Keys.F or Keys.K)
            {
                search.Focus();
                search.SelectAll();
                e.SuppressKeyPress = true;
            }
        };
        search.TextChanged += (_, _) => DrawRows();
        filter.SelectedIndexChanged += (_, _) => DrawRows();
        grid.SelectionChanged += (_, _) => ShowSelection();
        grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && edit.Enabled)
                EditRecord(Selected);
        };
        add.Click += (_, _) => EditRecord(null);
        edit.Click += (_, _) => EditRecord(Selected);
        remove.Click += async (_, _) => await RemoveAsync();
        complete.Click += async (_, _) => await CloseRentalAsync(cancel: false);
        cancelRental.Click += async (_, _) => await CloseRentalAsync(cancel: true);
        FormClosing += (_, e) => e.Cancel = busy;
        Shown += (_, _) => grid.Focus();
        DrawRows(initialRentalId);
    }

    private void BuildPage(RentalFilter rentalFilter)
    {
        filter.Visible = page == RecordPage.Rentals;
        complete.Visible = cancelRental.Visible = page == RecordPage.Rentals;
        (string name, string action) = page switch
        {
            RecordPage.Categories => ("Categorii", "Adauga categorie"),
            RecordPage.Customers => ("Clienti", "Adauga client"),
            RecordPage.Rentals => ("Inchirieri", "Inchiriere noua"),
            RecordPage.Payments => ("Plati", "Inregistreaza plata"),
            RecordPage.Users => ("Utilizatori", "Adauga utilizator"),
            _ => throw new InvalidOperationException()
        };
        Text = heading.Text = name;
        add.Text = action;
        search.PlaceholderText = page switch
        {
            RecordPage.Rentals => "Cauta masina, client sau nr. de contract",
            RecordPage.Payments => "Cauta plata, contract, masina sau client",
            RecordPage.Customers => "Cauta nume, telefon sau e-mail",
            RecordPage.Categories => "Cauta o categorie",
            _ => "Cauta un utilizator"
        };
        switch (page)
        {
            case RecordPage.Categories:
                Columns(("Denumire", 27), ("Descriere", 55), ("Automobile", 18));
                break;
            case RecordPage.Customers:
                Columns(("Nume complet", 29), ("Telefon", 22), ("E-mail", 33), ("Contracte", 16));
                break;
            case RecordPage.Rentals:
                Columns(("Nr.", 7), ("Masina", 21), ("Client", 20), ("Preluare", 13), ("Retur", 13),
                    ("Stare", 15), ("De incasat", 15));
                Choice<RentalFilter>[] filters =
                [
                    new(RentalFilter.All, "Toate inchirierile"),
                    new(RentalFilter.Open, "Inchirieri deschise"),
                    new(RentalFilter.DueToday, "Retururi azi"),
                    new(RentalFilter.Overdue, "Retururi intarziate"),
                    new(RentalFilter.Reserved, "Rezervate"),
                    new(RentalFilter.Completed, "Finalizate"),
                    new(RentalFilter.Cancelled, "Anulate"),
                    new(RentalFilter.BalanceDue, "Cu sold restant")
                ];
                filter.Items.AddRange(filters);
                filter.SelectedIndex = Math.Max(0, Array.FindIndex(filters, option => option.Value == rentalFilter));
                break;
            case RecordPage.Payments:
                Columns(("Nr.", 8), ("Contract", 12), ("Masina", 23), ("Client", 22),
                    ("Metoda", 14), ("Data", 12), ("Suma", 15));
                break;
            case RecordPage.Users:
                Columns(("Utilizator", 60), ("Rol", 40));
                break;
        }
    }

    private void Columns(params (string Title, int Weight)[] columns)
    {
        foreach (var (title, weight) in columns)
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = title, FillWeight = weight, MinimumWidth = 53, SortMode = DataGridViewColumnSortMode.NotSortable
            });
    }

    private object? Selected => grid.CurrentRow?.Tag;

    private void DrawRows(int? selectedId = null)
    {
        int previous = selectedId ?? (Selected is { } current ? Id(current) : 0);
        string term = search.Text.Trim();
        drawing = true;
        grid.SuspendLayout();
        try
        {
            grid.Rows.Clear();
            switch (page)
            {
                case RecordPage.Categories:
                    foreach (var c in fleet.Categories)
                        Row(c, term, c.Name, c.Description, fleet.Cars.Count(x => x.CategoryId == c.Id));
                    break;
                case RecordPage.Customers:
                    foreach (var c in fleet.Customers)
                        Row(c, term, c.Name, c.Phone, c.Email, fleet.Rentals.Count(x => x.CustomerId == c.Id));
                    break;
                case RecordPage.Rentals:
                    foreach (var r in fleet.Rentals.Where(MatchesStatus))
                    {
                        var car = fleet.Car(r.CarId);
                        var row = Row(r, term, $"#{r.Id}", car.Display, fleet.Customer(r.CustomerId).Name,
                            Fleet.Date(r.Start), Fleet.Date(r.End), fleet.RentalStatus(r),
                            r.IsCancelled ? "—" : Fleet.Money(fleet.Balance(r)));
                        if (row is not null && r.IsOpen)
                            row.Cells[5].Style.ForeColor = fleet.IsOverdue(r) ? Theme.Orange : Theme.Accent;
                    }
                    break;
                case RecordPage.Payments:
                    foreach (var p in fleet.Payments)
                    {
                        var rental = fleet.Rental(p.RentalId);
                        Row(p, term, $"#{p.Id}", $"#{p.RentalId}", fleet.Car(rental.CarId).Display, fleet.Customer(rental.CustomerId).Name,
                            Fleet.PaymentMethod(p.Method), Fleet.Date(p.Date), Fleet.Money(p.Amount));
                    }
                    break;
                case RecordPage.Users:
                    foreach (var u in fleet.Staff)
                        Row(u, term, u.Username, u.IsAdmin ? "Administrator" : u.Role == "OPERATOR" ? "Operator" : u.Role);
                    break;
            }

            if (grid.Rows.Count > 0)
            {
                int index = 0;
                if (previous != 0)
                {
                    var match = grid.Rows.Cast<DataGridViewRow>().FirstOrDefault(row => row.Tag is { } item && Id(item) == previous);
                    index = match?.Index ?? 0;
                }
                grid.CurrentCell = grid.Rows[index].Cells[0];
                grid.Rows[index].Selected = true;
            }

            feedback.ForeColor = Theme.Muted;
            feedback.Text = grid.Rows.Count switch
            {
                0 when term.Length == 0 && CurrentRentalFilter == RentalFilter.DueToday => "Niciun retur azi.",
                0 when term.Length == 0 && CurrentRentalFilter == RentalFilter.Overdue => "Niciun retur intarziat.",
                0 => "Niciun rezultat.",
                1 => "1 inregistrare",
                _ => $"{grid.Rows.Count} inregistrari"
            };
        }
        finally
        {
            grid.ResumeLayout();
            drawing = false;
        }

        ShowSelection();
    }

    private DataGridViewRow? Row(object item, string term, params object[] cells)
    {
        if (term.Length > 0 && !cells.Any(value => Matches(value.ToString() ?? "", term)))
            return null;

        var displayed = Array.ConvertAll(cells, static cell => cell is string text ? Theme.DisplayText(text) : cell);
        var row = grid.Rows[grid.Rows.Add(displayed)];
        row.Tag = item;
        return row;
    }

    internal static bool Matches(string text, string term) => System.Globalization.CultureInfo.CurrentCulture.CompareInfo
        .IndexOf(text, term, System.Globalization.CompareOptions.IgnoreCase |
            System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    private RentalFilter CurrentRentalFilter => (filter.SelectedItem as Choice<RentalFilter>)?.Value ?? RentalFilter.All;

    private bool MatchesStatus(Rental rental) => CurrentRentalFilter switch
    {
        RentalFilter.Open => rental.IsOpen,
        RentalFilter.DueToday => fleet.IsDueToday(rental),
        RentalFilter.Overdue => fleet.IsOverdue(rental),
        RentalFilter.Reserved => rental.IsOpen && rental.Start > fleet.Today,
        RentalFilter.Completed => rental.Status == "FINALIZATA",
        RentalFilter.Cancelled => rental.IsCancelled,
        RentalFilter.BalanceDue => !rental.IsCancelled && rental.End <= fleet.Today && fleet.Balance(rental) > 0,
        _ => true
    };

    private void ShowSelection()
    {
        if (drawing)
            return;

        var item = Selected;
        add.Enabled = !busy;
        edit.Enabled = !busy && item is not null && item is not Rental { IsOpen: false };
        remove.Enabled = !busy && item is not null && item is not Rental { IsCancelled: false } &&
            (item is not Staff user || user.Id != session.Id);
        complete.Enabled = !busy && item is Rental { IsOpen: true } rental && rental.Start <= fleet.Today;
        cancelRental.Enabled = !busy && item is Rental { IsOpen: true };
        selection.Text = item switch
        {
            Rental r when !r.IsCancelled => $"Total: {Fleet.Money(fleet.Total(r))}    ·    Incasat: {Fleet.Money(fleet.Paid(r))}" +
                (r.ContractRate is null ? "    ·    Tarif estimat" : ""),
            Rental r => $"Contract #{r.Id} · Anulat",
            Payment p => $"Contract #{p.RentalId}    ·    De incasat: {Fleet.Money(fleet.Balance(fleet.Rental(p.RentalId)))}",
            Staff u when u.Id == session.Id => "Contul tau",
            _ => ""
        };
    }

    private async void EditRecord(object? item)
    {
        if (busy)
            return;
        using var form = page switch
        {
            RecordPage.Categories => Editors.Category(database, item as Category),
            RecordPage.Customers => Editors.Customer(database, item as Customer),
            RecordPage.Rentals => Editors.Rental(database, fleet, item as Rental),
            RecordPage.Payments => Editors.Payment(database, fleet, item as Payment),
            RecordPage.Users => Editors.User(database, session, item as Staff),
            _ => throw new InvalidOperationException()
        };
        if (form.ShowDialog(this) == DialogResult.OK)
            await RefreshAfterChangeAsync();
    }

    private async Task RemoveAsync()
    {
        var selected = Selected;
        if (selected is null || !Editors.Confirms(this, "Stergeti", selected switch
        {
            Category c => $"categoria „{c.Name}”",
            Customer c => $"clientul „{c.Name}”",
            Payment p => $"plata #{p.Id}",
            Rental r => $"contractul anulat #{r.Id}",
            Staff u => $"contul „{u.Username}”",
            _ => "inregistrarea selectata"
        }))
            return;

        await ChangeAsync(() => selected switch
        {
            Category c => database.DeleteCategoryAsync(c.Id),
            Customer c => database.DeleteCustomerAsync(c.Id),
            Rental r => database.DeleteRentalAsync(r.Id),
            Payment p => database.DeletePaymentAsync(p),
            Staff u => database.DeleteStaffAsync(session, u.Id),
            _ => throw new InvalidOperationException()
        });
    }

    private async Task CloseRentalAsync(bool cancel)
    {
        if (Selected is not Rental rental || !Editors.Confirms(this,
            cancel ? "Anulati" : "Inregistrati returul pentru", $"contractul #{rental.Id}"))
            return;

        await ChangeAsync(() => database.CloseRentalAsync(rental.Id, cancel));
    }

    private Task RefreshAfterChangeAsync() => ChangeAsync(() => Task.CompletedTask);

    private async Task ChangeAsync(Func<Task> change)
    {
        busy = true;
        ShowSelection();
        try
        {
            await change();
            Changed = true;
            fleet = await database.LoadAsync(session);
            DrawRows();
        }
        catch (Exception ex)
        {
            Theme.ShowError(this, ex);
        }
        finally
        {
            busy = false;
            ShowSelection();
        }
    }

    private static int Id(object item) => item switch
    {
        Category c => c.Id, Customer c => c.Id, Rental r => r.Id, Payment p => p.Id, Staff u => u.Id, _ => 0
    };
}
