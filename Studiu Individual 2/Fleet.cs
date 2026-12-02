using System.Globalization;

namespace Studiu_Individual_2;

internal sealed record Category(int Id, string Name, string Description);
internal sealed record Car(int Id, int CategoryId, string Make, string Model, string Plate, decimal DailyRate, bool InService)
{
    public string Name => $"{Make} {Model}";
    public string Display => $"{Name} · {Plate}";
}
internal sealed record Customer(int Id, string Name, string Phone, string Email);
internal sealed record Rental(int Id, int CustomerId, int CarId, DateOnly Start, DateOnly End, string Status,
    decimal? ContractRate)
{
    public bool IsOpen => Status == "ACTIVA";
    public bool IsCancelled => Status == "ANULATA";
}
internal sealed record Payment(int Id, int RentalId, decimal Amount, string Method, DateOnly Date);
internal sealed record Staff(int Id, string Username, string Role)
{
    public bool IsAdmin => Role == "ADMIN";
}

internal sealed class Fleet
{
    public List<Category> Categories { get; } = [];
    public List<Car> Cars { get; } = [];
    public List<Customer> Customers { get; } = [];
    public List<Rental> Rentals { get; } = [];
    public List<Payment> Payments { get; } = [];
    public List<Staff> Staff { get; } = [];

    private Dictionary<int, Category> categories = [];
    private Dictionary<int, Car> cars = [];
    private Dictionary<int, Customer> customers = [];
    private Dictionary<int, Rental> rentals = [];
    private Dictionary<int, decimal> paidAmounts = [];
    private HashSet<int> outCars = [];

    public DateOnly Today { get; private set; }

    public void Index()
    {
        Today = DateOnly.FromDateTime(DateTime.Today);
        categories = Categories.ToDictionary(x => x.Id);
        cars = Cars.ToDictionary(x => x.Id);
        customers = Customers.ToDictionary(x => x.Id);
        rentals = Rentals.ToDictionary(x => x.Id);
        paidAmounts = Payments.GroupBy(x => x.RentalId).ToDictionary(x => x.Key, x => x.Sum(p => p.Amount));
        outCars = Rentals.Where(rental => rental.IsOpen && rental.Start <= Today).Select(rental => rental.CarId).ToHashSet();
    }

    public Category Category(int id) => categories[id];
    public Car Car(int id) => cars[id];
    public Customer Customer(int id) => customers[id];
    public Rental Rental(int id) => rentals[id];
    public bool IsOut(Car car) => outCars.Contains(car.Id);
    public bool IsAvailable(Car car) => car.InService && !IsOut(car);
    public decimal Paid(Rental rental) => paidAmounts.GetValueOrDefault(rental.Id);
    public decimal Total(Rental rental) => Math.Round(
        (rental.ContractRate ?? Car(rental.CarId).DailyRate) * (rental.End.DayNumber - rental.Start.DayNumber), 2);
    public decimal Balance(Rental rental) => Math.Max(0, Total(rental) - Paid(rental));
    public bool IsDueToday(Rental rental) => rental.IsOpen && rental.End == Today;
    public bool IsOverdue(Rental rental) => rental.IsOpen && rental.End < Today;

    public string RentalStatus(Rental rental) => rental.Status switch
    {
        "ACTIVA" when IsOverdue(rental) => "Retur intarziat",
        "ACTIVA" when rental.Start > Today => "Rezervata",
        "ACTIVA" => "Activa",
        "FINALIZATA" => "Finalizata",
        "ANULATA" => "Anulata",
        _ => rental.Status
    };

    private static readonly CultureInfo MoneyCulture = CultureInfo.GetCultureInfo("ro-MD");
    public static string Money(decimal value) => $"{value.ToString("N2", MoneyCulture)} lei";
    public static string Date(DateOnly date) => date.ToString("dd.MM.yyyy");

    public static string PaymentMethod(string method) => method switch
    {
        "CASH" => "Numerar",
        "CARD" => "Card",
        "TRANSFER" => "Transfer",
        "ONLINE" => "Online",
        _ => method
    };
}

