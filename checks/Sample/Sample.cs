using System;
using System.Drawing;
using System.Windows.Forms;

// A small pretend ledger, so that the check can press real buttons and change nothing that matters.
static class Sample
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        var form = new Form { Text = "Sample Ledger", ClientSize = new Size(760, 560), StartPosition = FormStartPosition.Manual, Location = new Point(40, 60), Font = new Font("Segoe UI", 10f) };
        int saves = 0;
        var saved = new Label { Name = "saved", Text = "Saved 0 times", AutoSize = true, Location = new Point(20, 500) };
        var amount = new TextBox { Name = "amount", AccessibleName = "Amount", Location = new Point(20, 330), Width = 160 };
        var search = new TextBox { Name = "search", AccessibleName = "Search customers", Location = new Point(200, 330), Width = 160 };
        var secret = new TextBox { Name = "secret", AccessibleName = "Password", UseSystemPasswordChar = true, Text = "hidden-words", Location = new Point(380, 330), Width = 160 };
        var kind = new ComboBox { Name = "kind", AccessibleName = "Kind", DropDownStyle = ComboBoxStyle.DropDownList, Location = new Point(20, 380), Width = 160 };
        kind.Items.AddRange(new object[] { "Invoice", "Credit note" });
        kind.SelectedIndex = 0;
        var paid = new CheckBox { Name = "paid", Text = "Paid", Location = new Point(200, 380), AutoSize = true };
        var grid = new DataGridView
        {
            Name = "customers", AccessibleName = "Customers", Location = new Point(20, 50), Size = new Size(700, 220), ReadOnly = true,
            AllowUserToAddRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        };
        grid.Columns.Add("customer", "Customer");
        grid.Columns.Add("balance", "Balance");
        grid.Rows.Add("Rose Ltd", "USD 41.00");
        grid.Rows.Add("Harbor Inc", "USD 1,250.00");
        Button Press(string text, int x, Action action)
        {
            var button = new Button { Text = text, Location = new Point(x, 440), AutoSize = true };
            button.Click += (_, _) => action();
            form.Controls.Add(button);
            return button;
        }
        // As in many programs, Enter anywhere in the window presses Save.
        form.AcceptButton = Press("&Save", 20, () => saved.Text = $"Saved {++saves} times: {amount.Text} {kind.Text} {(paid.Checked ? "paid" : "open")}");
        // The rows change places, as after a new customer.
        Press("Refresh", 130, () => { grid.Rows.Clear(); grid.Rows.Add("New Customer", "USD 7.00"); grid.Rows.Add("Harbor Inc", "USD 1,300.00"); grid.Rows.Add("Rose Ltd", "USD 41.00"); });
        Press("Details", 240, () => MessageBox.Show(form, "Opened in January", "Customer details"));
        var menu = new MenuStrip();
        var file = new ToolStripMenuItem("&File");
        file.DropDownItems.Add("&Delete all customers", null, (_, _) => grid.Rows.Clear());
        file.DropDownItems.Add("&Customer list", null, (_, _) => saved.Text = "List opened");
        menu.Items.Add(file);
        form.MainMenuStrip = menu;
        form.Controls.AddRange(new Control[] { menu, grid, amount, search, secret, kind, paid, saved });
        Application.Run(form);
    }
}
