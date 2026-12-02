using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System;
using System.Numerics;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace Mizon.Windows.UserControls;

/// <summary>Decorative optics on the cover. The stage owns input and decides when the poster can move.</summary>
public sealed partial class MusicVideoProjection : UserControl
{
    private readonly UISettings _settings = new();
    private Motion? _motion;
    private long _contrastToken;
    private string? _clip;
    private bool _active, _attached, _animationsEnabled, _pressed;

    public MusicVideoProjection() => InitializeComponent();

    internal void SetExposure(ImageSource? image)
    {
        if (!ReferenceEquals(Exposure.ImageSource, image)) Exposure.ImageSource = image;
    }

    internal void SetClip(string clipId)
    {
        if (_clip == clipId) return;
        _clip = clipId;
        var (rim, reflection) = clipId switch
        {
            "afterglow" => (Color.FromArgb(255, 255, 178, 109), Color.FromArgb(255, 255, 101, 128)),
            "blue-hour" => (Color.FromArgb(255, 157, 217, 255), Color.FromArgb(255, 125, 132, 241)),
            _ => (Color.FromArgb(255, 113, 255, 231), Color.FromArgb(255, 238, 102, 217))
        };
        ((SolidColorBrush)Resources["RimColor"]).Color = rim;
        var coating = ((LinearGradientBrush)Resources["OpticalCoating"]).GradientStops;
        coating[1].Color = coating[8].Color = rim;
        coating[5].Color = reflection;
        rim.A = 75;
        BloomColor.Color = rim;
        rim.A = 160;
        GlassTop.Color = rim;
        reflection.A = 154;
        GlassEdge.Color = reflection;
    }

    internal void SetActive(bool isVisiblePoster)
    {
        if (_active == isVisiblePoster) return;
        _active = isVisiblePoster;
        if (!_active) StopMotion();
    }

    internal void SetPointer(double x, double y)
    {
        if (!CanAnimate || !double.IsFinite(x) || !double.IsFinite(y)) return;
        var position = new Vector2((float)Math.Clamp(2 * x - 1, -1, 1), (float)Math.Clamp(2 * y - 1, -1, 1));
        Driver.Aim(position);
    }

    internal void ResetPointer()
    {
        _motion?.Aim(Vector2.Zero);
        if (_pressed)
        {
            _pressed = false;
            _motion?.Charge(false);
        }
    }

    internal void SetPressed(bool pressed)
    {
        if (!CanAnimate || _pressed == pressed) return;
        _pressed = pressed;
        Driver.Charge(pressed);
        if (!pressed) Pulse();
    }

    internal void Pulse()
    {
        if (CanAnimate) Driver.Pulse();
    }

    private bool CanAnimate => _attached && _active && _animationsEnabled && ProjectionField.Opacity > 0;
    private Motion Driver => _motion ??= new Motion(Optics, Caustic, Blades, GroundGlass, Wave);

    private void Projection_Loaded(object sender, RoutedEventArgs args)
    {
        if (_attached || !IsLoaded) return;
        _attached = true;
        _settings.AnimationsEnabledChanged += OnAnimationsEnabledChanged;
        _animationsEnabled = _settings.AnimationsEnabled;
        _contrastToken = ProjectionField.RegisterPropertyChangedCallback(OpacityProperty, OnContrastChanged);
    }

    private void Projection_Unloaded(object sender, RoutedEventArgs args)
    {
        if (!_attached || IsLoaded) return;
        _attached = false;
        _settings.AnimationsEnabledChanged -= OnAnimationsEnabledChanged;
        ProjectionField.UnregisterPropertyChangedCallback(OpacityProperty, _contrastToken);
        StopMotion();
        SetExposure(null);
    }

    private void OnContrastChanged(DependencyObject sender, DependencyProperty property)
    {
        if (ProjectionField.Opacity == 0) StopMotion();
    }

    private void OnAnimationsEnabledChanged(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_attached) return;
            _animationsEnabled = _settings.AnimationsEnabled;
            if (!_animationsEnabled) StopMotion();
        });
    }

    private void StopMotion()
    {
        _motion?.Dispose();
        _motion = null;
        _pressed = false;
    }

    // One damped compositor input drives the barrel, iris and moving highlight at different depths.
    private sealed class Motion : IDisposable
    {
        private readonly Visual _barrel, _glint, _iris, _glass, _wave;
        private readonly CompositionPropertySet _pose;
        private readonly SpringVector3NaturalMotionAnimation _aim;
        private readonly SpringScalarNaturalMotionAnimation _pressure;
        private readonly ScalarKeyFrameAnimation _waveLight;
        private readonly Vector3KeyFrameAnimation _waveRadius;
        private Vector2 _destination;

        internal Motion(UIElement barrel, UIElement glint, UIElement blades, UIElement glass, UIElement wave)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(barrel, true);
            ElementCompositionPreview.SetIsTranslationEnabled(glint, true);
            ElementCompositionPreview.SetIsTranslationEnabled(glass, true);
            _barrel = ElementCompositionPreview.GetElementVisual(barrel);
            _glint = ElementCompositionPreview.GetElementVisual(glint);
            _iris = ElementCompositionPreview.GetElementVisual(blades);
            _glass = ElementCompositionPreview.GetElementVisual(glass);
            _wave = ElementCompositionPreview.GetElementVisual(wave);
            _barrel.CenterPoint = _wave.CenterPoint = new Vector3(127, 93, 0);
            _iris.CenterPoint = new Vector3(98, 98, 0);
            var compositor = _barrel.Compositor;
            _pose = compositor.CreatePropertySet();
            _pose.InsertVector3("Aim", Vector3.Zero);
            _pose.InsertScalar("Charge", 0);
            Link(_barrel.Properties, "Translation", "Vector3(p.Aim.X * 10, p.Aim.Y * 6 + p.Charge * 2, 0)");
            Link(_barrel, "RotationAngleInDegrees", "p.Aim.X * 5 - p.Aim.Y * 2 - p.Charge * 3");
            Link(_barrel, "Scale", "Vector3(1 - p.Charge * 0.045, 1 - p.Charge * 0.09, 1)");
            Link(_glint.Properties, "Translation", "Vector3(p.Aim.X * -15, p.Aim.Y * -5, 0)");
            Link(_glass.Properties, "Translation", "Vector3(p.Aim.X * -5, p.Aim.Y * -3, 0)");
            Link(_iris, "RotationAngleInDegrees", "p.Aim.X * 13 + p.Charge * 31");
            _aim = compositor.CreateSpringVector3Animation();
            _aim.DampingRatio = .78f;
            _aim.Period = TimeSpan.FromMilliseconds(235);
            _pressure = compositor.CreateSpringScalarAnimation();
            _pressure.DampingRatio = .60f;
            _pressure.Period = TimeSpan.FromMilliseconds(260);

            var travel = TimeSpan.FromMilliseconds(650);
            using var ease = compositor.CreateCubicBezierEasingFunction(new Vector2(.15f, .65f), new Vector2(.25f, 1));
            _waveRadius = compositor.CreateVector3KeyFrameAnimation();
            _waveRadius.InsertKeyFrame(0, new Vector3(.72f, .72f, 1));
            _waveRadius.InsertKeyFrame(1, new Vector3(1.16f, 1.27f, 1), ease);
            _waveRadius.Duration = travel;
            _waveLight = compositor.CreateScalarKeyFrameAnimation();
            _waveLight.InsertKeyFrame(0, 0);
            _waveLight.InsertKeyFrame(.16f, .9f);
            _waveLight.InsertKeyFrame(1, 0, ease);
            _waveLight.Duration = travel;
        }

        private void Link(CompositionObject layer, string property, string formula)
        {
            using var expression = layer.Compositor.CreateExpressionAnimation(formula);
            expression.SetReferenceParameter("p", _pose);
            layer.StartAnimation(property, expression);
        }

        internal void Aim(Vector2 position)
        {
            if (Vector2.DistanceSquared(position, _destination) < .00004f) return;
            _destination = position;
            _aim.FinalValue = new Vector3(position, 0);
            _pose.StartAnimation("Aim", _aim);
        }

        internal void Charge(bool pressed)
        {
            _pressure.FinalValue = pressed ? 1 : 0;
            _pose.StartAnimation("Charge", _pressure);
        }

        internal void Pulse()
        {
            _wave.StartAnimation("Scale", _waveRadius);
            _wave.StartAnimation("Opacity", _waveLight);
        }

        public void Dispose()
        {
            _pose.StopAnimation("Aim");
            _pose.StopAnimation("Charge");
            _barrel.Properties.StopAnimation("Translation");
            _glint.Properties.StopAnimation("Translation");
            _glass.Properties.StopAnimation("Translation");
            _barrel.Properties.InsertVector3("Translation", Vector3.Zero);
            _glint.Properties.InsertVector3("Translation", Vector3.Zero);
            _glass.Properties.InsertVector3("Translation", Vector3.Zero);
            _barrel.StopAnimation("Scale");
            _barrel.StopAnimation("RotationAngleInDegrees");
            _iris.StopAnimation("RotationAngleInDegrees");
            _wave.StopAnimation("Scale");
            _wave.StopAnimation("Opacity");
            _barrel.RotationAngleInDegrees = _iris.RotationAngleInDegrees = 0;
            _barrel.Scale = _wave.Scale = Vector3.One;
            _wave.Opacity = 0;
            _aim.Dispose();
            _pressure.Dispose();
            _waveLight.Dispose();
            _waveRadius.Dispose();
            _pose.Dispose();
        }
    }
}
