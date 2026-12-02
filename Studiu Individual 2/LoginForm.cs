namespace Studiu_Individual_2;

public partial class LoginForm : Form
{
    internal RentalDatabase? Database { get; private set; }
    internal Staff? Session { get; private set; }

    public LoginForm()
    {
        InitializeComponent();
        Theme.Window(this);
        heading.Font = Theme.Heading;
        Theme.Input(usernameInput);
        Theme.Input(passwordInput);
        Theme.Button(signIn, true);

        Shown += (_, _) => passwordInput.Focus();
        signIn.Click += async (_, _) => await SignInAsync();
        Disposed += (_, _) => Database?.Dispose();
    }

    private async Task SignInAsync()
    {
        string username = usernameInput.Text.Trim();
        string password = passwordInput.Text;
        if (username.Length == 0 || password.Length == 0)
        {
            ShowFeedback("Introduceti utilizatorul si parola.", error: true);
            (username.Length == 0 ? usernameInput : passwordInput).Focus();
            return;
        }

        SetBusy(true);
        ShowFeedback("Se verifica parola…");
        RentalDatabase? candidate = null;
        try
        {
            var settings = ConnectionSettings.Read()
                ?? throw new OperationException("Configuratia aplicatiei lipseste.");
            candidate = new RentalDatabase(settings);
            var session = await candidate.SignInAsync(username, password);
            if (IsDisposed || !Visible)
                return;
            if (session is null)
            {
                ShowFeedback("Utilizator sau parola incorecta.", error: true);
                return;
            }

            await candidate.PrepareRentalRatesAsync();
            if (IsDisposed || !Visible)
                return;

            Database = candidate;
            candidate = null;
            Session = session;
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            if (!IsDisposed && Visible)
                ShowFeedback(Theme.Error(ex), error: true);
        }
        finally
        {
            candidate?.Dispose();
            if (!IsDisposed && Visible)
            {
                SetBusy(false);
                passwordInput.Focus();
                passwordInput.SelectAll();
            }
        }
    }

    private void ShowFeedback(string message, bool error = false)
    {
        feedback.ForeColor = error ? Theme.Orange : Theme.Muted;
        feedback.Text = message;
    }

    private void SetBusy(bool busy)
    {
        signIn.Enabled = usernameInput.Enabled = passwordInput.Enabled = !busy;
        UseWaitCursor = busy;
    }
}
