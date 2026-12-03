using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace TuckerAI.App.Views;

/// <summary>
/// Tucker: original friendly white character. Original artwork drawn in XAML -
/// smooth white body, two expressive eyes, small nose, gentle smile.
/// The blink and bob animations are built in code so no storyboards are needed
/// in XAML.
/// </summary>
public sealed partial class TuckerCharacter : UserControl
{
    private Storyboard? _blink;
    private Storyboard? _bob;
    private Storyboard? _bobFast;

    public event Action? Clicked;

    public TuckerCharacter()
    {
        InitializeComponent();

        Root.PointerEntered += (_, _) => Root.Opacity = 0.85;
        Root.PointerExited += (_, _) => Root.Opacity = 1;
        Loaded += (_, _) => StartAnimations();
        Unloaded += (_, _) => StopAnimations();
    }

    private void BuildAnimations()
    {
        if (_bob is not null) return;

        // Blink: a quick vertical squeeze of the eyes, twice every eight seconds.
        var blink = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        var eyes = new DoubleAnimationUsingKeyFrames();
        Storyboard.SetTarget(eyes, EyesTransform);
        Storyboard.SetTargetProperty(eyes, "ScaleY");
        void Frame(double value, double seconds) =>
            eyes.KeyFrames.Add(new LinearDoubleKeyFrame { Value = value, KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(seconds)) });
        Frame(1, 0);
        Frame(1, 2.6);
        Frame(0.08, 2.72);
        Frame(1, 2.84);
        Frame(1, 5.2);
        Frame(0.08, 5.32);
        Frame(1, 5.44);
        Frame(1, 8);
        blink.Children.Add(eyes);
        _blink = blink;

        // Idle bob: a calm three-pixel float.
        var bob = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        var idle = new DoubleAnimation { From = 0, To = -3, Duration = new Duration(TimeSpan.FromSeconds(1.4)) };
        Storyboard.SetTarget(idle, RootTransform);
        Storyboard.SetTargetProperty(idle, "TranslateY");
        bob.Children.Add(idle);
        _bob = bob;

        // Excited bob: quicker and slightly higher, when Tucker brings news.
        var bobFast = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        var excited = new DoubleAnimation { From = 0, To = -5, Duration = new Duration(TimeSpan.FromSeconds(0.45)) };
        Storyboard.SetTarget(excited, RootTransform);
        Storyboard.SetTargetProperty(excited, "TranslateY");
        bobFast.Children.Add(excited);
        _bobFast = bobFast;
    }

    private void StartAnimations()
    {
        BuildAnimations();
        _blink?.Begin();
        if (!Services.ReducedMotion) _bob?.Begin();
    }

    private void StopAnimations()
    {
        _blink?.Stop();
        _bob?.Stop();
        _bobFast?.Stop();
    }

    public void Excite(bool on)
    {
        BuildAnimations();
        _bob?.Stop();
        _bobFast?.Stop();
        if (Services.ReducedMotion) return;
        if (on) _bobFast?.Begin();
        else _bob?.Begin();
    }

    private void Root_PointerPressed(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        Excite(false);
        Clicked?.Invoke();
    }
}
