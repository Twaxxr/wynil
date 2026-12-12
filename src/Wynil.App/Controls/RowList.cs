using System.Windows.Automation.Peers;
using System.Windows.Controls;

namespace Wynil.App.Controls;

/// <summary>
/// Repeats settings rows. A plain ItemsControl reports every row as a data item, and WPF then hides a ListBox
/// inside that row from screen readers; here the controls of the rows are exposed directly.
/// </summary>
public sealed class RowList : ItemsControl
{
    public RowList() => Focusable = false;

    protected override AutomationPeer OnCreateAutomationPeer() => new FrameworkElementAutomationPeer(this);
}
