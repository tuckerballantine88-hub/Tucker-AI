using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace TuckerAI.App.Views;

/// <summary>
/// Tucker: original friendly white character. Original artwork drawn in XAML -
/// smooth white body, two expressive eyes, small nose, gentle smile.
/// </summary>
public sealed partial class TuckerCharacter : UserControl
{
    private bool _excited;

    public event Action? Clicked;

    public TuckerCharacter()
    {
        InitializeComponent();
        Root.PointerEntered += (_, _) => Root.Opacity = 0.85;
        Root.PointerExited += (_, _) => Root.Opacity = 1;
        Loaded += (_, _) => StartAnimations();
        Unloaded += (_, _) => StopAnimations();
    }

    private void StartAnimations()
    {
        Blink.Begin();
        if (!Services.ReducedMotion) Bob.Begin();
    }

    private void StopAnimations()
    {
        Blink.Stop(); Bob.Stop(); BobFast.Stop();
    }

    public void Excite(bool on)
    {
        _excited = on;
        Bob.Stop();
        BobFast.Stop();
        if (Services.ReducedMotion) return;
        if (on) BobFast.Begin(); else Bob.Begin();
    }

    private void Root_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Excite(false);
        Clicked?.Invoke();
    }
}
