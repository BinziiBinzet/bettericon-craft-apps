// How the checks open a pack list and act on its menu, as the pointer and the keys do.
using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class OpenList
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    static object Of(object of, string field) { return of.GetType().GetField(field, Any).GetValue(of); }

    // The menu of a list that is open, or was last.
    public static ToolStripDropDown Menu(ComboBox list) { return (ToolStripDropDown)Of(list, "menu"); }
    static ComboBox last;
    // This PC's own pointer stays where it is, and what it does over a menu is left out: the checks say where theirs is.
    sealed class StillPointer : IMessageFilter { public bool PreFilterMessage(ref Message m) { return (m.Msg == 0x0200 || m.Msg == 0x00A0 || m.Msg == 0x02A3) && last != null && Menu(last) != null && Menu(last).GetType().IsInstanceOfType(Control.FromHandle(m.HWnd)); } }
    static readonly StillPointer still = new StillPointer();
    public static ToolStripDropDown Open(ComboBox list)
    {
        Application.RemoveMessageFilter(still); Application.AddMessageFilter(still); last = list; list.Focus(); list.DroppedDown = true; Application.DoEvents();
        if (!list.DroppedDown || !Menu(list).Visible) throw new Exception("The list did not open its menu.");
        return Menu(list);
    }
    public static ToolStripMenuItem[] Rows(ToolStrip menu) { return menu.Items.OfType<ToolStripMenuItem>().ToArray(); }
    // The entry of the list a row stands for, or null for a creator, and what the row says at its right.
    public static object Entry(ToolStripItem row) { return row == null ? null : Of(row, "Item"); }
    public static string State(ToolStripItem row) { return (string)Of(row, "State"); }
    // The rows of a menu in words, a line as a bar, and a creator's with those of the submenu.
    public static string Words(ToolStrip menu)
    {
        return String.Join(", ", menu.Items.Cast<ToolStripItem>().Select(item => item is ToolStripSeparator ? "|" : item.AccessibleName + (((ToolStripMenuItem)item).HasDropDownItems ? " > [" + Words(((ToolStripMenuItem)item).DropDown) + "]" : "")));
    }
    // The rows that stand for an entry, those of the submenus too.
    public static ToolStripMenuItem[] Entries(ToolStrip menu) { return Rows(menu).SelectMany(row => row.HasDropDownItems ? Rows(row.DropDown) : new[] { row }).ToArray(); }
    public static ToolStripMenuItem RowOf(ComboBox list, object entry) { return Entries(Menu(list)).Single(row => Object.Equals(Entry(row), entry)); }
    public static ToolStripMenuItem Selected(ToolStrip menu) { return Rows(menu).FirstOrDefault(row => row.Selected); }
    // The menu that has the keys: the list's, or the submenu that is open in it.
    public static ToolStripDropDown Active(ComboBox list)
    {
        ToolStripMenuItem open = Rows(Menu(list)).FirstOrDefault(row => row.HasDropDownItems && row.DropDown.Visible);
        return open == null ? Menu(list) : open.DropDown;
    }

    static Point Middle(ToolStripItem row) { return new Point(row.Bounds.Left + row.Bounds.Width / 2, row.Bounds.Top + row.Bounds.Height / 2); }
    static IntPtr Packed(Point at) { return new IntPtr(unchecked((at.Y << 16) | (at.X & 0xFFFF))); }
    // The pointer comes to a row, and before that into its submenu. A menu takes no notice of a pointer that is where it was as the
    // menu opened, as this PC's is.
    public static void Point(ToolStripMenuItem row)
    {
        ToolStripDropDown menu = (ToolStripDropDown)row.Owner; ToolStripMenuItem creator = Rows(Menu(last)).FirstOrDefault(one => one.HasDropDownItems && one.DropDown == menu);
        if (creator != null && !menu.Visible) {
            foreach (ToolStripMenuItem other in Rows(creator.Owner)) if (other.HasDropDownItems && other.DropDown.Visible) other.HideDropDown();
            Point(creator); creator.ShowDropDown(); Application.DoEvents();
        }
        typeof(ToolStrip).GetField("mouseEnterWhenShown", Any).SetValue(menu, new Point(Int32.MaxValue, Int32.MaxValue));
        typeof(ToolStrip).GetMethod("OnMouseMove", Any).Invoke(menu, new object[] { new MouseEventArgs(MouseButtons.None, 0, Middle(row).X, Middle(row).Y, 0) });
    }
    public static void Leave(ToolStrip menu) { typeof(ToolStrip).GetMethod("OnMouseLeave", Any).Invoke(menu, new object[] { EventArgs.Empty }); }
    public static void Click(ToolStripMenuItem row)
    {
        Point(row); IntPtr menu = row.Owner.Handle, at = Packed(Middle(row));
        SendMessage(menu, 0x0201, new IntPtr(1), at); SendMessage(menu, 0x0202, IntPtr.Zero, at);
    }
    // One notch of the wheel with the pointer on this row. It reaches the menu, or, as Windows can be set, the list that has the keys.
    public static ToolStripMenuItem Wheel(ComboBox list, ToolStripMenuItem row, int notch, bool toMenu = true)
    {
        ToolStrip menu = row.Owner; Point at = Middle(row);
        SendMessage(toMenu ? menu.Handle : list.Handle, 0x020A, new IntPtr(notch << 16), Packed(menu.PointToScreen(at)));
        return menu.GetItemAt(at) as ToolStripMenuItem;
    }
    // A key, handed to what has the keys as the message loop does it. held: it doesn't come up yet.
    public static void Key(ComboBox list, Keys key, bool held = false)
    {
        Control at = list.DroppedDown ? Active(list) : (Control)list; Message down = Message.Create(at.Handle, 0x0100, new IntPtr((int)key), new IntPtr(1));
        if (!at.PreProcessMessage(ref down)) SendMessage(at.Handle, 0x0100, new IntPtr((int)key), new IntPtr(1));
        if (held || at.IsDisposed) return;
        at = list.DroppedDown ? Active(list) : (Control)list; SendMessage(at.Handle, 0x0101, new IntPtr((int)key), new IntPtr(unchecked((int)0xC0000001)));
    }
}
