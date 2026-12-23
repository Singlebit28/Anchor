using System.Windows.Controls;

namespace Anchor.App.Controls;

/// <summary>
/// A check box that reports every change the user makes. Click alone misses screen readers, which toggle without clicking;
/// Checked and Unchecked would also report changes that come from data binding.
/// </summary>
public sealed class ToggleBox : CheckBox
{
    public event EventHandler? Toggled;

    public ToggleBox() => SetResourceReference(StyleProperty, typeof(CheckBox));

    protected override void OnToggle()
    {
        base.OnToggle();
        Toggled?.Invoke(this, EventArgs.Empty);
    }
}
