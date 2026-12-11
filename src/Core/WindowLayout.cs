using System;
using System.Drawing;
using System.Windows.Forms;

// Keep the legacy VIDA controls in their original coordinate system. Windows
// still virtualizes DPI for the proprietary UI/ActiveX controls in this process.
static class WindowLayout
{
    public static Rectangle FitBounds(Rectangle bounds, Rectangle workArea)
    {
        int width = Math.Min(bounds.Width, workArea.Width);
        int height = Math.Min(bounds.Height, workArea.Height);
        return new Rectangle(
            Math.Max(workArea.Left, Math.Min(bounds.Left, workArea.Right - width)),
            Math.Max(workArea.Top, Math.Min(bounds.Top, workArea.Bottom - height)),
            width, height);
    }

    public static void FitWindow(Form form, IWin32Window owner, bool center)
    {
        Screen screen = owner != null ? Screen.FromHandle(owner.Handle)
            : (form.Visible ? Screen.FromControl(form) : Screen.FromPoint(Cursor.Position));
        Rectangle area = screen.WorkingArea;
        form.MinimumSize = new Size(Math.Min(form.MinimumSize.Width, area.Width),
            Math.Min(form.MinimumSize.Height, area.Height));
        if (form.WindowState != FormWindowState.Normal) return;

        Rectangle bounds = FitBounds(form.Bounds, area);
        if (center)
        {
            Control ownerControl = owner as Control;
            Rectangle anchor = ownerControl != null ? ownerControl.RectangleToScreen(ownerControl.ClientRectangle) : area;
            bounds.Location = new Point(anchor.Left + (anchor.Width - bounds.Width) / 2,
                anchor.Top + (anchor.Height - bounds.Height) / 2);
            bounds = FitBounds(bounds, area);
        }
        form.Bounds = bounds;
    }

    public static void ConfigureWindow(Form form, IWin32Window owner, Size preferredSize, Size minimumSize)
    {
        form.StartPosition = FormStartPosition.Manual;
        form.Size = preferredSize;
        form.MinimumSize = minimumSize;
        FitWindow(form, owner, true);
        form.Load += delegate { FitWindow(form, owner, true); };
        form.ResizeEnd += delegate { FitWindow(form, null, false); };
        form.Activated += delegate { FitWindow(form, null, false); };
    }

    public static Panel CreateViewport(Control content, Size minimumContentSize)
    {
        return new ContentViewport(content, minimumContentSize);
    }

    public static void PrepareDialog(Form dialog, IWin32Window owner)
    {
        Size preferredSize = dialog.Size;
        Size contentSize = dialog.ClientSize;
        Panel content = new Panel();
        content.Size = contentSize;
        Control[] controls = new Control[dialog.Controls.Count];
        dialog.Controls.CopyTo(controls, 0);
        dialog.SuspendLayout();
        content.Controls.AddRange(controls);
        dialog.Controls.Add(CreateViewport(content, contentSize));
        dialog.ResumeLayout(true);
        ConfigureWindow(dialog, owner, preferredSize, new Size(320, 240));
    }

    public static void WrapToolbar(Panel toolbar, params Control[][] rows)
    {
        toolbar.SuspendLayout();
        toolbar.Padding = Padding.Empty;
        FlowLayoutPanel[] panels = new FlowLayoutPanel[rows.Length];
        bool layingOut = false;
        Action arrange = delegate
        {
            if (layingOut) return;
            layingOut = true;
            try
            {
                int top = 0;
                foreach (FlowLayoutPanel row in panels)
                {
                    row.Width = toolbar.ClientSize.Width;
                    row.Location = new Point(0, top);
                    row.Height = row.GetPreferredSize(new Size(row.Width, 0)).Height;
                    top += row.Height;
                }
                toolbar.Height = top + toolbar.Height - toolbar.ClientSize.Height;
            }
            finally
            {
                layingOut = false;
            }
        };
        for (int i = 0; i < rows.Length; i++)
        {
            FlowLayoutPanel row = new FlowLayoutPanel();
            panels[i] = row;
            row.WrapContents = true;
            row.Padding = new Padding(6, 3, 6, 3);
            row.Margin = Padding.Empty;
            foreach (Control control in rows[i])
            {
                control.Dock = DockStyle.None;
                control.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                control.Margin = new Padding(3, 3, 5, 3);
                Button button = control as Button;
                if (button != null)
                {
                    button.MinimumSize = new Size(Math.Min(300, button.Width), button.Height);
                    button.AutoSize = true;
                    button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                    button.AutoEllipsis = true;
                    button.MaximumSize = new Size(300, 0);
                }
                Label label = control as Label;
                if (label != null)
                {
                    label.AutoSize = true;
                    label.MaximumSize = new Size(420, 0);
                    label.Margin = new Padding(3, 7, 5, 3);
                }
                row.Controls.Add(control);
            }
            toolbar.Controls.Add(row);
        }
        foreach (FlowLayoutPanel row in panels)
            row.Layout += delegate { arrange(); };
        toolbar.Layout += delegate { arrange(); };
        toolbar.ResumeLayout(true);
        arrange();
    }

    private sealed class ContentViewport : Panel
    {
        private readonly Control content;
        private readonly Size minimumContentSize;
        private bool layingOut;

        public ContentViewport(Control content, Size minimumContentSize)
        {
            this.content = content;
            this.minimumContentSize = minimumContentSize;
            Dock = DockStyle.Fill;
            AutoScroll = true;
            content.Dock = DockStyle.None;
            content.Anchor = AnchorStyles.Top | AnchorStyles.Left;
            content.Location = Point.Empty;
            content.Size = minimumContentSize;
            Controls.Add(content);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (content == null || layingOut) return;
            layingOut = true;
            try
            {
                // Include existing scrollbars before deciding which ones are
                // needed, so enlarging a window can remove both scrollbars.
                int width = ClientSize.Width + (VerticalScroll.Visible ? SystemInformation.VerticalScrollBarWidth : 0);
                int height = ClientSize.Height + (HorizontalScroll.Visible ? SystemInformation.HorizontalScrollBarHeight : 0);
                bool horizontal = width < minimumContentSize.Width;
                bool vertical = height < minimumContentSize.Height;
                if (vertical && width - SystemInformation.VerticalScrollBarWidth < minimumContentSize.Width) horizontal = true;
                if (horizontal && height - SystemInformation.HorizontalScrollBarHeight < minimumContentSize.Height) vertical = true;
                if (vertical) width -= SystemInformation.VerticalScrollBarWidth;
                if (horizontal) height -= SystemInformation.HorizontalScrollBarHeight;
                content.Size = new Size(Math.Max(minimumContentSize.Width, width),
                    Math.Max(minimumContentSize.Height, height));
            }
            finally
            {
                layingOut = false;
            }
        }
    }
}
