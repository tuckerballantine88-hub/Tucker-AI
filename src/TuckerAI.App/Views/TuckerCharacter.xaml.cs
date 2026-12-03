using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace TuckerAI.App.Views;

/// <summary>
/// Tucker: original friendly white character. Original artwork drawn in XAML -
/// smooth white body, two expressive eyes, small nose, gentle smile.
/// </summary>
public sealed partial class TuckerCharacter : UserControl
{
    private Storyboard _blink = null!;
    private Storyboard _bob = null!;
    private Storyboard _bobFast = null!;

    public event Action? Clicked;

    public TuckerCharacter()
    {
        InitializeComponent();
        // The storyboards live in this control's resource dictionary.
        _blink = (Storyboard)Resources["Blink"];
        _bob = (Storyboard)Resources["Bob"];
        _bobFast = (Storyboard)Resources["BobFast"];

        Root.PointerEntered += (_, _) => Root.Opacity = 0.85;
        Root.PointerExited += (_, _) => Root.Opacity = 1;
        Loaded += (_, _) => StartAnimations();
        Unloaded += (_, _) => StopAnimations();
    }

    private void StartAnimations()
    {
        _blink.Begin();
        if (!Services.ReducedMotion) _bob.Begin();
    }

    private void StopAnimations()
    {
        _blink.Stop();
        _bob.Stop();
        _bobFast.Stop();
    }

    public void Excite(bool on)
    {
        _bob.Stop();
        _bobFast.Stop();
        if (Services.ReducedMotion) return;
        if (on) _bobFast.Begin();
        else _bob.Begin();
    }

    private void Root_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Excite(false);
        Clicked?.Invoke();
    }
}
