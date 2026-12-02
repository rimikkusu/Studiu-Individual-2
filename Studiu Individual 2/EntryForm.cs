namespace Studiu_Individual_2;

public partial class EntryForm : Form
{
    private bool saving;
    private int fieldHeight;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<Task>? Save { get; set; }

    public EntryForm()
    {
        InitializeComponent();
        Theme.Window(this);
        heading.Font = Theme.Heading;
        subheading.ForeColor = Theme.Muted;
        feedback.ForeColor = Theme.Orange;
        Theme.Button(cancel);
        Theme.Button(save, true);
        save.Click += async (_, _) =>
        {
            if (Save is not null)
                await RunAsync(async () => { await Save(); return true; });
        };
        FormClosing += (_, e) => e.Cancel = saving;
        Load += (_, _) =>
        {
            int maxHeight = Screen.FromHandle(Handle).WorkingArea.Height - Height + ClientSize.Height - 30;
            if (subheading.Text.Length > 0)
            {
                int shift = subheading.Bottom + ScalePixels(7) - fields.Top;
                fields.SetBounds(fields.Left, fields.Top + shift, fields.Width, fields.Height - shift);
            }
            else
                subheading.Hide();

            int frame = fields.Top + ClientSize.Height - fields.Bottom;
            ClientSize = new Size(ClientSize.Width, Math.Min(maxHeight, frame + ScalePixels(fieldHeight + 9)));
        };
    }

    internal EntryForm(string title, string description = "") : this()
    {
        Text = heading.Text = title;
        subheading.Text = description;
    }

    internal TextBox AddText(string label, string value, int maximum, bool secret = false, bool multiline = false)
    {
        string display = secret ? value : Theme.DisplayText(value);
        var box = new TextBox
        {
            Text = display, MaxLength = maximum, UseSystemPasswordChar = secret,
            Multiline = multiline, ScrollBars = multiline ? ScrollBars.Vertical : ScrollBars.None
        };
        if (display != value)
            box.Tag = value;
        return Add(label, box, multiline ? 91 : 58);
    }

    internal DateTimePicker AddDate(string label, DateOnly value)
    {
        var date = new DateTimePicker { Format = DateTimePickerFormat.Custom, CustomFormat = "dd.MM.yyyy" };
        var dateTime = value.ToDateTime(TimeOnly.MinValue);
        date.Value = dateTime < date.MinDate ? date.MinDate : dateTime > date.MaxDate ? date.MaxDate : dateTime;
        return Add(label, date);
    }

    internal NumericUpDown AddAmount(string label, decimal value, decimal maximum)
    {
        return Add(label, new NumericUpDown
        {
            Minimum = Math.Min(0, value), Maximum = Math.Max(value, maximum),
            DecimalPlaces = 2, ThousandsSeparator = true, Value = value, Increment = 1
        });
    }

    internal ComboBox AddChoice<T>(string label, IEnumerable<Choice<T>> choices, T selected)
    {
        var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, IntegralHeight = false, MaxDropDownItems = 12 };
        combo.Items.AddRange(choices.Cast<object>().ToArray());
        for (int i = 0; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is Choice<T> choice && EqualityComparer<T>.Default.Equals(choice.Value, selected))
            {
                combo.SelectedIndex = i;
                break;
            }
        }
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0)
            combo.SelectedIndex = 0;
        return Add(label, combo);
    }

    internal CheckBox AddCheck(string label, bool value) => Add(null,
        new CheckBox { Text = label, AccessibleName = label, Checked = value, ForeColor = Theme.Text }, 31);

    internal Label AddInformation(string label, string value)
    {
        return Add(label, Theme.Label(value, Theme.Small, Theme.Accent), 50);
    }

    internal void AddDeleteAction(Func<Task<bool>> action)
    {
        var delete = new Button
        {
            Text = "Sterge", Location = new Point(fields.Left, save.Top), Size = new Size(100, save.Height),
            Anchor = AnchorStyles.Left | AnchorStyles.Bottom
        };
        Theme.Button(delete);
        delete.ForeColor = Theme.Danger;
        delete.Click += async (_, _) =>
        {
            delete.Enabled = false;
            await RunAsync(action);
            if (!IsDisposed)
                delete.Enabled = true;
        };
        Controls.Add(delete);
    }

    private T Add<T>(string? label, T input, int height = 54) where T : Control
    {
        if (label is not null)
        {
            var caption = Theme.Label(label, Theme.Strong, Theme.Muted);
            caption.Dock = DockStyle.Fill;
            caption.Margin = Padding.Empty;
            fields.RowStyles.Add(new RowStyle(SizeType.Absolute, 21));
            fields.Controls.Add(caption, 0, fields.RowCount++);
            input.AccessibleName = label;
        }

        input.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        input.Margin = new Padding(0, 2, 3, 0);
        if (input is not (CheckBox or Label))
            Theme.Input(input);
        if (input is TextBox { Multiline: true })
            input.Height = 62;
        if (input is Label)
            input.Height = 24;

        fields.RowStyles.Add(new RowStyle(SizeType.Absolute, height - (label is null ? 0 : 21)));
        fields.Controls.Add(input, 0, fields.RowCount++);
        fieldHeight += height;
        return input;
    }

    private int ScalePixels(int value) => value * DeviceDpi / 96;

    private async Task RunAsync(Func<Task<bool>> action)
    {
        if (saving)
            return;

        saving = true;
        save.Enabled = cancel.Enabled = fields.Enabled = false;
        feedback.Text = "";
        try
        {
            if (await action())
            {
                saving = false;
                DialogResult = DialogResult.OK;
                Close();
            }
        }
        catch (Exception ex)
        {
            feedback.Text = Theme.Error(ex);
        }
        finally
        {
            saving = false;
            if (!IsDisposed)
                save.Enabled = cancel.Enabled = fields.Enabled = true;
        }
    }

    internal static string TextValue(TextBox input)
    {
        // Keep the stored spelling when the user leaves this field as displayed.
        if (input.Tag is string original && input.Text == Theme.DisplayText(original))
            return original.Trim();

        return input.Text.Trim();
    }

    internal static string Required(TextBox input, string name)
    {
        string value = TextValue(input);
        if (value.Length == 0)
            throw new OperationException($"Completati {name}.");
        return value;
    }

    internal static T Selected<T>(ComboBox input, string name) => input.SelectedItem is Choice<T> selected
        ? selected.Value
        : throw new OperationException($"Selectati {name}.");
}

internal sealed record Choice<T>(T Value, string Text)
{
    public override string ToString() => Theme.DisplayText(Text);
}
