namespace DriverScout.App;

internal sealed class IdList : ListBox
{
    internal IdList()
    {
        Dock = DockStyle.Fill;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        HorizontalScrollbar = true;
        DrawMode = DrawMode.OwnerDrawFixed;
        Font = Ui.IdFont;
        Margin = Padding.Empty;
        UpdateMetrics();
    }

    internal void SetItems(string[] items)
    {
        BeginUpdate();
        try
        {
            Items.Clear();
            Items.AddRange(items);
            UpdateExtent();
        }
        finally
        {
            EndUpdate();
        }
        UpdateMetrics();
    }

    private void UpdateExtent()
    {
        const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        HorizontalExtent = Items.Count == 0 ? 0 : Items.Cast<string>()
            .Max(item => TextRenderer.MeasureText(item, Font, Size.Empty, flags).Width) + Ui.Dip(this, 8);
    }

    private void UpdateMetrics()
    {
        var itemHeight = Font.Height + Ui.Dip(this, 5);
        var height = itemHeight * Math.Clamp(Items.Count, 1, 3) + Ui.Dip(this, 2);
        var reserveVertical = Items.Count > 3 ? SystemInformation.VerticalScrollBarWidth : 0;
        if (HorizontalExtent > Math.Max(1, ClientSize.Width - reserveVertical))
            height += SystemInformation.HorizontalScrollBarHeight;
        if (ItemHeight != itemHeight)
            ItemHeight = itemHeight;
        if (Height != height)
            Height = height;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateMetrics();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        UpdateExtent();
        UpdateMetrics();
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index >= 0 && e.Index < Items.Count)
            UiTheme.DrawChoice(e, GetItemText(Items[e.Index]) ?? "", HorizontalExtent);
    }
}
