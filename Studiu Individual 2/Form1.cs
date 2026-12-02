namespace Studiu_Individual_2;

public partial class Form1 : Form
{
    private enum CarState { All, Available, Rented, Unavailable }
    private enum CarSort { Name, Rate }

    private readonly ToolTip tips = new();
    private RentalDatabase? database;
    private Staff? session;
    private Fleet? fleet;
    private CarSort sortBy = CarSort.Name;
    private bool descending;
    private bool busy;
    private bool changingFilters;
    private bool drawingVehicles;
    private Rental[] activeRentals = [];
    private Rental? displayedRental;

    internal bool SignOutRequested { get; private set; }

    public Form1()
    {
        InitializeComponent();
        Theme.Window(this);
        DoubleBuffered = true;
        heading.Font = Theme.Heading;
        selectedName.Font = Theme.Heading;
        selectedState.Font = rentalTitle.Font = returnsHeading.Font = Theme.Strong;
        selectedPlate.ForeColor = rentalClient.ForeColor = rentalDate.ForeColor = results.ForeColor = Theme.Muted;
        navRule.BackColor = summaryRule.BackColor = Theme.Line;
        listPanel.BackColor = detailsPanel.BackColor = returnsPanel.BackColor = Theme.Surface;
        emptyList.ForeColor = Theme.Muted;
        emptyList.BringToFront();

        foreach (var tab in navigation.Controls.OfType<Button>())
            Theme.Tab(tab, tab == carsNav);
        foreach (var button in new[] { refresh, account, addCar, clearFilters, mainAction, editCar, viewRental, returnsToday, overdueReturns })
            Theme.Button(button, primary: button == addCar || button == mainAction, quiet: button == clearFilters);

        Theme.Input(search);
        Theme.Input(category);
        Theme.Input(stateFilter);
        Theme.Grid(vehicles);
        rateColumn.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        nameColumn.HeaderCell.SortGlyphDirection = SortOrder.Ascending;

        tips.SetToolTip(search, "Cautare rapida (Ctrl+F)");
        tips.SetToolTip(refresh, "Actualizeaza lista (F5)");
        nameColumn.ToolTipText = "Sorteaza dupa marca si model";
        rateColumn.ToolTipText = "Sorteaza dupa tarif";
        Disposed += (_, _) => tips.Dispose();
    }

    internal Form1(RentalDatabase database, Staff session) : this()
    {
        this.database = database;
        this.session = session;
        usersNav.Visible = session.IsAdmin;
        tips.SetToolTip(account, Theme.DisplayText($"Conectat ca {session.Username}"));
        stateFilter.Items.AddRange([
            new Choice<CarState>(CarState.All, "Toate starile"),
            new Choice<CarState>(CarState.Available, "Disponibile"),
            new Choice<CarState>(CarState.Rented, "Inchiriate"),
            new Choice<CarState>(CarState.Unavailable, "Indisponibile")
        ]);
        stateFilter.SelectedIndex = 0;
        KeyPreview = true;

        search.TextChanged += (_, _) => ApplyFilters();
        category.SelectedIndexChanged += (_, _) => ApplyFilters();
        stateFilter.SelectedIndexChanged += (_, _) => ApplyFilters();
        vehicles.SelectionChanged += (_, _) => ShowSelection();
        vehicles.ColumnHeaderMouseClick += (_, e) => SortByColumn(e.ColumnIndex);
        vehicles.CellDoubleClick += async (_, e) =>
        {
            if (e.RowIndex >= 0 && SelectedCar is { } car)
                await EditCarAsync(car);
        };
        carsNav.Click += (_, _) => vehicles.Focus();
        clearFilters.Click += (_, _) => ClearFilters();
        rentalsNav.Click += async (_, _) => await OpenPageAsync(RecordPage.Rentals);
        customersNav.Click += async (_, _) => await OpenPageAsync(RecordPage.Customers);
        paymentsNav.Click += async (_, _) => await OpenPageAsync(RecordPage.Payments);
        categoriesNav.Click += async (_, _) => await OpenPageAsync(RecordPage.Categories);
        usersNav.Click += async (_, _) => await OpenPageAsync(RecordPage.Users);
        returnsToday.Click += async (_, _) => await OpenPageAsync(RecordPage.Rentals, RentalFilter.DueToday);
        overdueReturns.Click += async (_, _) => await OpenPageAsync(RecordPage.Rentals, RentalFilter.Overdue);
        addCar.Click += async (_, _) => await EditCarAsync(null);
        editCar.Click += async (_, _) =>
        {
            if (SelectedCar is { } car)
                await EditCarAsync(car);
        };
        mainAction.Click += async (_, _) => await RunSelectedActionAsync();
        viewRental.Click += async (_, _) => await OpenSelectedRentalsAsync();
        refresh.Click += async (_, _) => await RefreshAsync();
        account.Click += (_, _) =>
        {
            SignOutRequested = true;
            Close();
        };

        Shown += async (_, _) =>
        {
            await RefreshAsync();
            if (!IsDisposed && fleet is not null)
                vehicles.Focus();
        };
        FormClosing += (_, e) => e.Cancel = busy;
        KeyDown += async (_, e) =>
        {
            if (e.Control && e.KeyCode is Keys.F or Keys.K)
            {
                search.Focus();
                search.SelectAll();
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.F5)
            {
                e.SuppressKeyPress = true;
                await RefreshAsync();
            }
        };

        SetBusy(false);
    }

    private Car? SelectedCar => vehicles.CurrentRow?.Tag as Car;
    private int U(int value) => value * DeviceDpi / 96;

    private async Task RefreshAsync()
    {
        if (busy || database is null || session is null)
            return;

        SetBusy(true);
        results.Text = "Se incarca...";
        try
        {
            fleet = await database.LoadAsync(session);
            if (session.IsAdmin)
                session = fleet.Staff.FirstOrDefault(user => user.Id == session.Id) ?? session;

            usersNav.Visible = session.IsAdmin;
            tips.SetToolTip(account, Theme.DisplayText($"Conectat ca {session.Username}"));
            ReloadCategories();
            int today = fleet.Rentals.Count(fleet.IsDueToday);
            int overdue = fleet.Rentals.Count(fleet.IsOverdue);
            returnsToday.Text = $"Astazi ({today})";
            overdueReturns.Text = $"Intarziate ({overdue})";
            DrawVehicles();
        }
        catch (Exception ex)
        {
            results.Text = Theme.Error(ex);
            if (fleet is not null)
                Theme.ShowError(this, ex);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void ReloadCategories()
    {
        if (fleet is null)
            return;

        int previous = (category.SelectedItem as Choice<int>)?.Value ?? 0;
        changingFilters = true;
        category.BeginUpdate();
        try
        {
            category.Items.Clear();
            category.Items.Add(new Choice<int>(0, "Toate categoriile"));
            category.Items.AddRange(fleet.Categories
                .Select(item => new Choice<int>(item.Id, item.Name)).Cast<object>().ToArray());
            category.SelectedIndex = fleet.Categories.FindIndex(item => item.Id == previous) + 1;
        }
        finally
        {
            category.EndUpdate();
            changingFilters = false;
        }
    }

    private void ApplyFilters()
    {
        if (!changingFilters)
            DrawVehicles();
    }

    private void ClearFilters()
    {
        changingFilters = true;
        try
        {
            search.Clear();
            if (category.Items.Count > 0)
                category.SelectedIndex = 0;
            stateFilter.SelectedIndex = 0;
        }
        finally
        {
            changingFilters = false;
        }

        DrawVehicles();
        search.Focus();
    }

    private void SortByColumn(int index)
    {
        if (index != nameColumn.Index && index != rateColumn.Index)
            return;

        var selectedSort = index == nameColumn.Index ? CarSort.Name : CarSort.Rate;
        descending = sortBy == selectedSort && !descending;
        sortBy = selectedSort;
        var order = descending ? SortOrder.Descending : SortOrder.Ascending;
        nameColumn.HeaderCell.SortGlyphDirection = sortBy == CarSort.Name ? order : SortOrder.None;
        rateColumn.HeaderCell.SortGlyphDirection = sortBy == CarSort.Rate ? order : SortOrder.None;
        DrawVehicles();
    }

    private void DrawVehicles()
    {
        if (fleet is null)
            return;

        int? selectedId = SelectedCar?.Id;
        int categoryId = (category.SelectedItem as Choice<int>)?.Value ?? 0;
        var state = (stateFilter.SelectedItem as Choice<CarState>)?.Value ?? CarState.All;
        string term = search.Text.Trim();
        clearFilters.Visible = categoryId != 0 || state != CarState.All || term.Length > 0;

        var matching = fleet.Cars.Where(car =>
            (categoryId == 0 || car.CategoryId == categoryId) &&
            (state == CarState.All || StateOf(fleet, car) == state) &&
            (term.Length == 0 || RecordsForm.Matches(
                $"{car.Display} {fleet.Category(car.CategoryId).Name}", term)));

        var sorted = (sortBy, descending) switch
        {
            (CarSort.Rate, true) => matching.OrderByDescending(car => car.DailyRate).ThenBy(car => car.Name),
            (CarSort.Rate, false) => matching.OrderBy(car => car.DailyRate).ThenBy(car => car.Name),
            (_, true) => matching.OrderByDescending(car => car.Name),
            _ => matching.OrderBy(car => car.Name)
        };

        drawingVehicles = true;
        vehicles.SuspendLayout();
        try
        {
            vehicles.Rows.Clear();
            DataGridViewRow? previousRow = null;
            foreach (var car in sorted.ThenBy(car => car.Plate))
            {
                var carState = StateOf(fleet, car);
                int index = vehicles.Rows.Add(Theme.DisplayText(car.Name), Theme.DisplayText(car.Plate),
                    Theme.DisplayText(fleet.Category(car.CategoryId).Name), Fleet.Money(car.DailyRate), StateLabel(carState));
                var row = vehicles.Rows[index];
                row.Tag = car;
                row.Cells[stateColumn.Index].Style.ForeColor = StateColor(carState);
                if (car.Id == selectedId)
                    previousRow = row;
            }

            if (vehicles.Rows.Count > 0)
            {
                var row = previousRow ?? vehicles.Rows[0];
                vehicles.CurrentCell = row.Cells[nameColumn.Index];
                row.Selected = true;
            }
        }
        finally
        {
            vehicles.ResumeLayout();
            drawingVehicles = false;
        }

        int count = vehicles.Rows.Count;
        emptyList.Text = fleet.Cars.Count == 0 ? "Nu ai adaugat nicio masina." : "Nu am gasit nicio masina.";
        emptyList.Visible = count == 0;
        results.Text = clearFilters.Visible
            ? $"{count} din {fleet.Cars.Count} masini"
            : $"{fleet.Cars.Count} masini, {fleet.Cars.Count(fleet.IsAvailable)} disponibile";

        ShowSelection();
    }

    private void ShowSelection()
    {
        if (drawingVehicles)
            return;

        var car = SelectedCar;
        if (fleet is null || car is null)
        {
            activeRentals = [];
            displayedRental = null;
            selectedName.Text = "Selecteaza o masina";
            selectedPlate.Text = selectedState.Text = "";
            rentalSummary.Visible = mainAction.Visible = viewRental.Visible = editCar.Visible = false;
            detailsPanel.Height = U(63);
            returnsPanel.Top = detailsPanel.Bottom + U(12);
            return;
        }

        var open = fleet.Rentals.Where(rental => rental.CarId == car.Id && rental.IsOpen);
        activeRentals = open.Where(rental => rental.Start <= fleet.Today).ToArray();
        displayedRental = activeRentals.Length switch
        {
            1 => activeRentals[0],
            0 => open.Where(rental => rental.Start > fleet.Today).OrderBy(rental => rental.Start).FirstOrDefault(),
            _ => null
        };

        var state = StateOf(fleet, car);
        selectedName.Text = Theme.DisplayText(car.Name);
        selectedPlate.Text = Theme.DisplayText(car.Plate);
        selectedState.Text = StateLabel(state);
        selectedState.ForeColor = StateColor(state);

        bool hasSeveral = activeRentals.Length > 1;
        bool showSummary = hasSeveral || displayedRental is not null;
        rentalSummary.Visible = showSummary;
        rentalSummary.Height = U(hasSeveral ? 33 : 70);
        if (hasSeveral)
        {
            rentalTitle.Text = $"{activeRentals.Length} inchirieri in curs";
            rentalClient.Visible = rentalDate.Visible = false;
        }
        else if (displayedRental is { } rental)
        {
            bool reserved = rental.Start > fleet.Today;
            rentalTitle.Text = reserved ? $"Rezervare #{rental.Id}" : $"Inchiriere #{rental.Id}";
            rentalClient.Text = Theme.DisplayText($"Client: {fleet.Customer(rental.CustomerId).Name}");
            rentalDate.Text = reserved ? $"Preluare: {Fleet.Date(rental.Start)}" : $"Retur: {Fleet.Date(rental.End)}";
            rentalDate.ForeColor = fleet.IsOverdue(rental) ? Theme.Orange : Theme.Muted;
            rentalClient.Visible = rentalDate.Visible = true;
        }

        bool canAct = state != CarState.Unavailable;
        bool showLink = !hasSeveral && displayedRental is not null;
        mainAction.Text = hasSeveral ? "Alege inchirierea" : state == CarState.Rented ? "Inregistreaza retur" : "Inchiriaza masina";
        viewRental.Text = state == CarState.Rented ? "Vezi inchirierea" : "Vezi rezervarea";
        mainAction.Visible = canAct;
        viewRental.Visible = showLink;
        editCar.Visible = true;
        mainAction.Enabled = viewRental.Enabled = editCar.Enabled = !busy;

        mainAction.Top = showSummary ? rentalSummary.Bottom + U(7) : U(98);
        editCar.Top = viewRental.Top = canAct ? mainAction.Bottom + U(6) : mainAction.Top;
        editCar.Width = showLink ? viewRental.Left - editCar.Left - U(7) : mainAction.Width;
        detailsPanel.Height = editCar.Bottom + U(13);
        returnsPanel.Top = detailsPanel.Bottom + U(12);
    }

    private async Task RunSelectedActionAsync()
    {
        if (busy || fleet is null || database is null || SelectedCar is not { } car)
            return;

        if (activeRentals.Length > 1)
        {
            await OpenSelectedRentalsAsync();
            return;
        }

        if (activeRentals.Length == 1)
        {
            var rental = activeRentals[0];
            if (!Editors.Confirms(this, "Inregistrezi returul pentru",
                $"{car.Display} (inchirierea #{rental.Id})"))
                return;

            SetBusy(true);
            try
            {
                await database.CloseRentalAsync(rental.Id, cancel: false);
            }
            catch (Exception ex)
            {
                Theme.ShowError(this, ex);
                return;
            }
            finally
            {
                SetBusy(false);
            }

            await RefreshAsync();
            return;
        }

        if (!fleet.IsAvailable(car))
            return;

        if (fleet.Customers.Count == 0)
        {
            MessageBox.Show(this, "Adauga mai intai un client.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            await OpenPageAsync(RecordPage.Customers);
            return;
        }

        using var editor = Editors.Rental(database, fleet, null, initialCar: car);
        if (editor.ShowDialog(this) == DialogResult.OK)
            await RefreshAsync();
    }

    private Task OpenSelectedRentalsAsync()
    {
        if (SelectedCar is not { } car)
            return Task.CompletedTask;

        return OpenPageAsync(RecordPage.Rentals, RentalFilter.Open, car.Plate, displayedRental?.Id);
    }

    private async Task OpenPageAsync(RecordPage target, RentalFilter filter = RentalFilter.All,
        string initialSearch = "", int? initialRentalId = null)
    {
        if (busy || database is null || session is null || fleet is null ||
            (target == RecordPage.Users && !session.IsAdmin))
            return;

        using var form = new RecordsForm(target, database, session, fleet, filter, initialSearch, initialRentalId);
        form.ShowDialog(this);
        if (form.Changed)
            await RefreshAsync();
    }

    private async Task EditCarAsync(Car? car)
    {
        if (busy || database is null || fleet is null)
            return;

        if (fleet.Categories.Count == 0)
        {
            MessageBox.Show(this, "Adauga mai intai o categorie.", Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            await OpenPageAsync(RecordPage.Categories);
            return;
        }

        using var editor = Editors.Car(database, fleet, car);
        if (car is not null)
            editor.AddDeleteAction(async () =>
            {
                if (!Editors.Confirms(editor, "Stergi", car.Display))
                    return false;

                await database.DeleteCarAsync(car.Id);
                return true;
            });

        if (editor.ShowDialog(this) == DialogResult.OK)
            await RefreshAsync();
    }

    private void SetBusy(bool value)
    {
        busy = value;
        refresh.Enabled = account.Enabled = !value;
        UseWaitCursor = value;
        bool ready = !value && fleet is not null;
        navigation.Enabled = addCar.Enabled = vehicles.Enabled = ready;
        search.Enabled = category.Enabled = stateFilter.Enabled = clearFilters.Enabled = ready;
        returnsToday.Enabled = overdueReturns.Enabled = ready;
        ShowSelection();
    }

    private static CarState StateOf(Fleet fleet, Car car) => fleet.IsOut(car) ? CarState.Rented :
        car.InService ? CarState.Available : CarState.Unavailable;

    private static string StateLabel(CarState state) => state switch
    {
        CarState.Available => "Disponibila",
        CarState.Rented => "Inchiriata",
        _ => "Indisponibila"
    };

    private static Color StateColor(CarState state) => state switch
    {
        CarState.Available => Theme.Accent,
        CarState.Rented => Theme.Orange,
        _ => Theme.Muted
    };
}
