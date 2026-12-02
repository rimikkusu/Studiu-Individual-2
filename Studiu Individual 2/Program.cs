namespace Studiu_Individual_2;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();

        while (true)
        {
            using var login = new LoginForm();
            if (login.ShowDialog() != DialogResult.OK || login.Database is null || login.Session is null)
                return;

            using var dashboard = new Form1(login.Database, login.Session);
            Application.Run(dashboard);
            if (!dashboard.SignOutRequested)
                return;
        }
    }
}
