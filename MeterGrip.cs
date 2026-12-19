namespace EdgeMeter;

// Independent owned windows keep just the end caps interactive while the
// layered meter body remains click-through across application boundaries.
internal sealed class MeterGrip : Form
{
    readonly MeterWindow meter;
    readonly ContextMenuStrip menu;
    bool vertical;
    bool tail;
    bool available;
    public MeterGrip(MeterWindow meter, ContextMenuStrip menu)
    {
        this.meter = meter;
        this.menu = menu;
        Text = "Edge Meter · 移動ハンドル";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(12, 18, 23);
        Cursor = Cursors.SizeAll;
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80;
            return p;
        }
    }

    public void SetAppearance(bool vertical, bool tail, bool available)
    {
        if (this.vertical == vertical && this.tail == tail && this.available == available) return;
        this.vertical = vertical;
        this.tail = tail;
        this.available = available;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        meter.BeginDrag(PointToScreen(e.Location));
        Capture = true;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (Capture) meter.ContinueDrag(PointToScreen(e.Location));
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            menu.Show(this, e.Location);
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        meter.FinishDrag();
        Capture = false;
    }
    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) meter.FinishDrag();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var grip = new Pen(Color.FromArgb(96, 123, 133));
        if (vertical)
            e.Graphics.DrawLine(grip, Width / 2 - 2, tail ? 2 : Height / 2, Width / 2 + 2, tail ? 2 : Height / 2);
        else
            e.Graphics.DrawLine(grip, tail ? 2 : Width / 2, Height / 2 - 2, tail ? 2 : Width / 2, Height / 2 + 2);
        if (tail)
        {
            using var status = new SolidBrush(available ? Color.FromArgb(55, 222, 167) : Color.FromArgb(255, 193, 77));
            if (vertical) e.Graphics.FillEllipse(status, Width / 2f - 1.5f, Height - 6, 3, 3);
            else e.Graphics.FillEllipse(status, Width - 6, Height / 2f - 1.5f, 3, 3);
        }
    }
}
