namespace ShackPorts;

public sealed class LabelDialog : Form
{
    readonly DeviceRecord rec;
    readonly List<DeviceRecord> related;
    readonly ComboBox box;
    readonly TextBox role, notes;
    readonly CheckedListBox relList;

    public LabelDialog(DeviceRecord rec, IEnumerable<string> boxNames, List<DeviceRecord> related)
    {
        this.rec = rec;
        this.related = related;
        Text = "Name this device";
        Icon = App.AppIcon;
        Font = new Font("Segoe UI", 9f);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(520, related.Count > 0 ? 470 : 300);

        var t = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 2 };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var info = new Label
        {
            AutoSize = true, MaximumSize = new Size(480, 0), ForeColor = Color.DimGray, Margin = new Padding(0, 0, 0, 10),
            Text = $"{rec.LastName}\n{rec.Kind}{(rec.LastCom != "" ? "  ·  " + rec.LastCom : "")}{(rec.VidPid != "" ? "  ·  USB " + rec.VidPid : "")}{(rec.Serial != "" ? "  ·  serial " + rec.Serial : "")}"
        };
        t.Controls.Add(info, 0, 0); t.SetColumnSpan(info, 2);

        box = new ComboBox { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDown, Text = rec.Box };
        box.Items.AddRange(boxNames.Cast<object>().ToArray());
        AddRow(t, "Box / radio:", box, 1);
        var hint = new Label { Text = "The physical thing, e.g. IC-7610, Anytone cable, NanoVNA", AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 8f), Margin = new Padding(3, 0, 0, 6) };
        t.Controls.Add(hint, 1, 2);

        role = new TextBox { Dock = DockStyle.Fill, Text = rec.Role };
        AddRow(t, "Used for:", role, 3);
        var hint2 = new Label { Text = "e.g. CAT / CI-V, RX audio, programming, firmware updates", AutoSize = true, ForeColor = Color.Gray, Font = new Font("Segoe UI", 8f), Margin = new Padding(3, 0, 0, 6) };
        t.Controls.Add(hint2, 1, 4);

        notes = new TextBox { Dock = DockStyle.Fill, Multiline = true, Height = 60, ScrollBars = ScrollBars.Vertical, Text = rec.Notes };
        AddRow(t, "Notes:", notes, 5);

        relList = new CheckedListBox { Dock = DockStyle.Fill, CheckOnClick = true, Height = 130, IntegralHeight = false };
        if (related.Count > 0)
        {
            var rl = new Label { Text = "Give the same box name to these related entries (same internal hub, or plugged in at the same moment):", AutoSize = true, MaximumSize = new Size(480, 0), Margin = new Padding(0, 10, 0, 4) };
            t.Controls.Add(rl, 0, 6); t.SetColumnSpan(rl, 2);
            foreach (var o in related)
            {
                var txt = $"{o.Kind,-14}  {o.LastName}{(o.LastCom != "" && !o.LastName.Contains(o.LastCom) ? " " + o.LastCom : "")}{(o.Box != "" ? "   [now: " + o.Box + "]" : "")}{(o.Present ? "" : "   (not connected)")}";
                relList.Items.Add(txt, o.Box == "" || o.Box == rec.Box && rec.Box != "");
            }
            t.Controls.Add(relList, 0, 7); t.SetColumnSpan(relList, 2);
        }

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8) };
        var ok = new Button { Text = "Save", DialogResult = DialogResult.OK, Width = 90 };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 90 };
        buttons.Controls.Add(cancel); buttons.Controls.Add(ok);
        AcceptButton = ok; CancelButton = cancel;
        ok.Click += (_, _) => Apply();

        Controls.Add(t);
        Controls.Add(buttons);
    }

    static void AddRow(TableLayoutPanel t, string label, Control c, int row)
    {
        t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 0, 0) }, 0, row);
        t.Controls.Add(c, 1, row);
    }

    void Apply()
    {
        rec.Box = box.Text.Trim();
        rec.Role = role.Text.Trim();
        rec.Notes = notes.Text.Trim();
        rec.UserLabelled = true;
        for (int i = 0; i < related.Count; i++)
        {
            if (!relList.GetItemChecked(i)) continue;
            var o = related[i];
            o.Box = rec.Box;
            if (o.Role == "") o.Role = o.Kind;
            o.UserLabelled = true;
        }
    }
}
