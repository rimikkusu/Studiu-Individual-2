using System.Drawing.Drawing2D;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Npgsql;

namespace Studiu_Individual_2;

internal static class Theme
{
    public static readonly Color Canvas = Color.FromArgb(28, 30, 28);
    public static readonly Color Surface = Color.FromArgb(38, 41, 38);
    public static readonly Color Raised = Color.FromArgb(49, 53, 49);
    public static readonly Color Line = Color.FromArgb(63, 68, 63);
    public static readonly Color Text = Color.FromArgb(237, 239, 235);
    public static readonly Color Muted = Color.FromArgb(177, 185, 175);
    public static readonly Color Accent = Color.FromArgb(174, 207, 159);
    public static readonly Color Orange = Color.FromArgb(230, 173, 128);
    public static readonly Color Danger = Color.FromArgb(237, 155, 147);

    public static readonly Font Body = new("Segoe UI", 10);
    public static readonly Font Small = new("Segoe UI", 9);
    public static readonly Font Strong = new("Segoe UI Semibold", 10);
    public static readonly Font Heading = new("Segoe UI Semibold", 18);
    public static readonly Font Brand = new("Segoe UI Semibold", 16);
    public static readonly Font CarName = new("Segoe UI Semibold", 12);
    public static readonly Font Number = new("Segoe UI Semibold", 21);
    public static readonly Font Icon = new("Segoe MDL2 Assets", 11);

    private static readonly ConditionalWeakTable<Button, ButtonStyle> ButtonStyles = new();

    public static void Window(Form form)
    {
        form.BackColor = Canvas;
        form.ForeColor = Text;
        form.Font = Body;
        form.HandleCreated += (_, _) =>
        {
            int enabled = 1;
            DwmSetWindowAttribute(form.Handle, 20, ref enabled, sizeof(int));
        };
    }

    public static void Button(Button button, bool primary = false, bool quiet = false)
    {
        button.UseVisualStyleBackColor = false;
        button.BackColor = primary ? Accent : Surface;
        button.ForeColor = primary ? Canvas : Text;
        button.Font = Strong;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.FlatAppearance.BorderColor = Line;
        button.FlatAppearance.MouseOverBackColor = Raised;
        button.Cursor = Cursors.Hand;
        var style = ButtonStyles.GetValue(button, AttachButtonStyle);
        style.Primary = primary;
        style.Quiet = quiet;
        button.Invalidate();
    }

    public static void Tab(Button button, bool selected)
    {
        Button(button, quiet: true);
        ButtonStyles.GetValue(button, AttachButtonStyle).Selected = selected;
        button.ForeColor = selected ? Text : Muted;
        button.Invalidate();
    }

    private static ButtonStyle AttachButtonStyle(Button button)
    {
        var style = new ButtonStyle();
        button.MouseEnter += (_, _) => { style.Hovered = true; button.Invalidate(); };
        button.MouseLeave += (_, _) => { style.Hovered = false; button.Invalidate(); };
        button.MouseDown += (_, _) => button.Invalidate();
        button.MouseUp += (_, _) => button.Invalidate();
        button.Paint += (_, e) =>
        {
            if (button.Width <= 2 || button.Height <= 2)
                return;

            Color background = button.Parent?.BackColor ?? Canvas;
            e.Graphics.Clear(background);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = Rectangle.Inflate(button.ClientRectangle, -1, -1);
            using var outline = RoundPath(bounds, 4 * button.DeviceDpi / 96);
            Color fill = background;
            if (button.Enabled)
            {
                if (style.Primary)
                    fill = style.Hovered ? Color.FromArgb(190, 219, 179) : Accent;
                else if (style.Hovered || style.Selected)
                    fill = Raised;
                else if (!style.Quiet)
                    fill = button.BackColor;
            }
            using var brush = new SolidBrush(fill);
            e.Graphics.FillPath(brush, outline);
            if (button.Focused || (!style.Primary && !style.Quiet))
            {
                using var border = new Pen(button.Focused ? Muted : Line);
                e.Graphics.DrawPath(border, outline);
            }

            if (style.Selected)
            {
                using var underline = new SolidBrush(Accent);
                e.Graphics.FillRectangle(underline, bounds.Left, bounds.Bottom - 1, bounds.Width, 2);
            }

            var textBounds = Rectangle.Inflate(button.ClientRectangle, -5, 0);
            TextRenderer.DrawText(e.Graphics, button.Text, button.Font, textBounds,
                button.Enabled ? button.ForeColor : Color.FromArgb(126, 133, 125),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        };
        return style;
    }

    private sealed class ButtonStyle
    {
        public bool Primary;
        public bool Quiet;
        public bool Selected;
        public bool Hovered;
    }

    public static void Input(Control input)
    {
        input.Font = Body;
        input.BackColor = Surface;
        input.ForeColor = Text;
        if (input is TextBox text)
            text.BorderStyle = BorderStyle.FixedSingle;
        if (input is ComboBox combo)
        {
            combo.FlatStyle = FlatStyle.Standard;
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.DrawItem += DrawChoice;
            ApplyNativeTheme(combo, "DarkMode_CFD");
        }
        if (input is DateTimePicker date)
            date.CalendarMonthBackground = Surface;
    }

    private static void DrawChoice(object? sender, DrawItemEventArgs e)
    {
        if (sender is not ComboBox combo || e.Index < 0)
            return;

        bool selected = e.State.HasFlag(DrawItemState.Selected) && !e.State.HasFlag(DrawItemState.ComboBoxEdit);
        using var brush = new SolidBrush(selected ? Raised : Surface);
        e.Graphics.FillRectangle(brush, e.Bounds);
        var bounds = Rectangle.Inflate(e.Bounds, -4, 0);
        TextRenderer.DrawText(e.Graphics, combo.GetItemText(combo.Items[e.Index]), combo.Font, bounds, Text,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
    }

    public static string DisplayText(string value) =>
        Regex.Replace(value.Normalize(NormalizationForm.FormD), @"\p{M}+", "").Normalize();

    public static Label Label(string text, Font? font = null, Color? color = null) => new()
    {
        Text = DisplayText(text), Font = font ?? Body, ForeColor = color ?? Text,
        BackColor = Color.Transparent, TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
    };

    public static void Rounded(Control control, int radius)
    {
        void SetRegion()
        {
            if (control.Width < 2 || control.Height < 2)
                return;
            using var path = RoundPath(new Rectangle(0, 0, control.Width, control.Height), radius);
            var previous = control.Region;
            control.Region = new Region(path);
            previous?.Dispose();
        }

        SetRegion();
        control.SizeChanged += (_, _) => SetRegion();
    }

    public static GraphicsPath RoundPath(Rectangle rectangle, int radius)
    {
        var path = new GraphicsPath();
        int size = Math.Min(Math.Min(rectangle.Width, rectangle.Height), radius * 2);
        if (size <= 1)
        {
            path.AddRectangle(rectangle);
            return path;
        }

        path.AddArc(rectangle.Left, rectangle.Top, size, size, 180, 90);
        path.AddArc(rectangle.Right - size, rectangle.Top, size, size, 270, 90);
        path.AddArc(rectangle.Right - size, rectangle.Bottom - size, size, size, 0, 90);
        path.AddArc(rectangle.Left, rectangle.Bottom - size, size, size, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Grid(DataGridView grid)
    {
        grid.BackgroundColor = Surface;
        grid.BorderStyle = BorderStyle.None;
        grid.GridColor = Line;
        grid.EnableHeadersVisualStyles = false;
        grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
        grid.ColumnHeadersHeight = 42;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Raised, ForeColor = Muted, SelectionBackColor = Raised, SelectionForeColor = Text,
            Font = Strong, Padding = new Padding(9, 0, 4, 0)
        };
        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Surface, ForeColor = Text, SelectionBackColor = Color.FromArgb(61, 78, 59),
            SelectionForeColor = Text, Font = Body, Padding = new Padding(9, 0, 4, 0)
        };
        grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(42, 45, 42);
        grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        grid.RowTemplate.Height = 34;
        grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        foreach (Control child in grid.Controls)
            if (child is ScrollBar)
                ApplyNativeTheme(child, "DarkMode_Explorer");
    }

    public static string Error(Exception ex) => ex switch
    {
        OperationException => ex.Message,
        PostgresException { SqlState: "23505", ConstraintName: "automobile_numar_inmatriculare_key" }
            => "Acest numar de inmatriculare este deja inregistrat.",
        PostgresException { SqlState: "23505", ConstraintName: "clienti_email_unique" }
            => "Aceasta adresa de e-mail este deja inregistrata.",
        PostgresException { SqlState: "23505", ConstraintName: "categorii_auto_denumire_unique" }
            => "Exista deja o categorie cu aceasta denumire.",
        PostgresException { SqlState: "23505" } => "Inregistrarea exista deja. Verificati valorile unice.",
        PostgresException { SqlState: "23503" } => "Inregistrarea are legaturi cu alte date sau selectia nu mai exista.",
        PostgresException { SqlState: "28P01" } => "Aplicatia nu poate accesa baza de date.",
        PostgresException { SqlState: "42501" } => "Contul PostgreSQL nu are permisiunea necesara.",
        PostgresException { SqlState: "55P03" or "40001" or "40P01" } => "Datele sunt folosite de alta operatiune. Incercati din nou.",
        NpgsqlException => "Baza de date este indisponibila momentan.",
        ArgumentException => "Verificati campurile si formatul datelor introduse.",
        _ => "Operatiunea nu a reusit. Incercati din nou."
    };

    public static void ShowError(IWin32Window owner, Exception ex) =>
        MessageBox.Show(owner, Error(ex), "Inchirieri auto", MessageBoxButtons.OK, MessageBoxIcon.Warning);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    private static void ApplyNativeTheme(Control control, string name)
    {
        if (control.IsHandleCreated)
            SetWindowTheme(control.Handle, name, null);
        control.HandleCreated += (_, _) => SetWindowTheme(control.Handle, name, null);
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string appName, string? idList);
}

internal sealed class SurfacePanel : Panel
{
    public SurfacePanel()
    {
        BackColor = Theme.Surface;
        DoubleBuffered = true;
        ResizeRedraw = true;
        Theme.Rounded(this, 5);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (Width <= 1 || Height <= 1)
            return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var outline = Theme.RoundPath(new Rectangle(0, 0, Width - 1, Height - 1), 5);
        using var pen = new Pen(Theme.Line);
        e.Graphics.DrawPath(pen, outline);
    }
}


