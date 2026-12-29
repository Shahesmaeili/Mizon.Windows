using System.Numerics;
using System.Xml.Linq;
using Mizon.Windows.Features.Music.Suggestions;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Composition;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Hosting;
using Windows.UI.Xaml.Markup;
using Windows.UI.Xaml.Media.Animation;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Shapes;
using CompositionTarget = Windows.UI.Xaml.Media.CompositionTarget;

internal sealed partial class StartProfileView
{
    private sealed partial class StartSuggestionCard
    {
        private static readonly XNamespace Xaml = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";
        private readonly MusicSuggestionArrivalPaths _paths = new();
        private readonly List<Polyline> _strands = [];
        private readonly List<Ellipse> _strandTips = [];
        private FrameworkElement? _titleVisual, _artistVisual;
        private Storyboard? _songTransition, _coverTransition;
        private readonly TranslateTransform _headerOffset = new(), _titleOffset = new(), _artistOffset = new();
        private Vector2 _cloud, _pointer;
        private SpriteVisual? _shadow;
        private long _animationStart;
        private double _scrimFrom;
        private bool _rendering, _wasPlaying;

        private T Part<T>(string name) where T : class
        {
            var value = _overlay.FindName(name);
            if (value is T part) return part;
            if (typeof(T) == typeof(Slider) && value is WinRT.IWinRTObject projected)
                return (T)(object)new Slider(projected.NativeObject);
            throw new InvalidDataException($"Missing suggestion card part: {name} ({value?.GetType().FullName ?? "null"}).");
        }

        private Grid LoadSharedCard()
        {
            // Read the card used by the WinUI application. Keep compatibility edits
            // limited to syntax, bindings and controls unavailable in inbox XAML.
            using var stream = typeof(StartProfileView).Assembly.GetManifestResourceStream("StartSuggestion.SharedCard.xaml")
                ?? throw new InvalidDataException("The shared suggestion card is missing.");
            var source = XDocument.Load(stream);
            var layer = new XElement(source.Descendants(Xaml + "Grid")
                .Single(node => (string?)node.Attribute(X + "Name") == "ResultLayer"));
            layer.SetAttributeValue(XNamespace.Xmlns + "x", X.NamespaceName);
            layer.Attribute("Visibility")?.Remove();

            foreach (var node in layer.DescendantsAndSelf().ToArray())
            {
                switch (node.Name.LocalName)
                {
                    case "FeatureButton":
                        node.Name = Xaml + "Button";
                        break;
                    case "SymbolIcon":
                        var symbol = (string?)node.Attribute("Symbol") ?? string.Empty;
                        var icon = symbol switch
                        {
                            "Sparkle" => "sparkle", "ArrowShuffle" => "shuffle", "Dismiss" => "dismiss",
                            "MusicNote1" => "note", "ArrowUpRight" => "external", "Pause" => "pause", _ => "play"
                        };
                        var size = (string?)node.Attribute("FontSize") ?? "14";
                        node.Name = Xaml + "Image";
                        node.Attribute("Symbol")?.Remove();
                        node.Attribute("FontSize")?.Remove();
                        node.Attribute("Foreground")?.Remove();
                        node.SetAttributeValue("Width", size);
                        node.SetAttributeValue("Height", size);
                        node.SetAttributeValue("Tag", icon);
                        break;
                    case "SystemBackdropElement":
                        node.Name = Xaml + "Border";
                        node.SetAttributeValue(X + "Name", "SharedCardBackdrop");
                        node.RemoveNodes();
                        break;
                }

                foreach (var attribute in node.Attributes().Where(attribute => !attribute.IsNamespaceDeclaration).ToArray())
                {
                    var name = attribute.Name.LocalName;
                    if (attribute.Value.StartsWith("{x:Bind", StringComparison.Ordinal) ||
                        attribute.Value == "{StaticResource AccentButtonStyle}" ||
                        name is "Loaded" or "Unloaded" or "Click" or "PreviewKeyDown" or "ValueChanged" or
                            "GotFocus" or "LostFocus" or "PointerPressed" or "PointerMoved" or "PointerReleased" or
                            "PointerCanceled" or "PointerCaptureLost")
                    {
                        attribute.Remove();
                        continue;
                    }

                    if (attribute.Value.StartsWith("{ThemeResource ", StringComparison.Ordinal))
                        attribute.Value = ResolveThemeValue(attribute.Value[15..^1], name);
                }

                ExpandDefinitions(node, "ColumnDefinitions", "ColumnDefinition", "Width");
                ExpandDefinitions(node, "RowDefinitions", "RowDefinition", "Height");
            }

            layer.Descendants(Xaml + "Grid").Single(node => (string?)node.Attribute(X + "Name") == "ResultCard")
                .SetAttributeValue("FlowDirection", _persian ? "RightToLeft" : "LeftToRight");
            var root = (Grid)XamlReader.Load(layer.ToString(SaveOptions.DisableFormatting));
            BindGlyphs(root);
            return root;
        }

        private string ResolveThemeValue(string key, string property) => key switch
        {
            "LayerFillColorDefaultBrush" => _light ? "#80FFFFFF" : "#0DFFFFFF",
            "MenuFlyoutPresenterBorderBrush" => _light ? "#24000000" : "#1AFFFFFF",
            "MenuFlyoutPresenterBorderThemeThickness" => "1",
            "SubtleFillColorSecondaryBrush" => _light ? "#09000000" : "#0FFFFFFF",
            _ => property == "Foreground" ? (_light ? "#9E000000" : "#C5FFFFFF") : "Transparent"
        };

        private static void ExpandDefinitions(XElement node, string property, string entry, string dimension)
        {
            if (node.Attribute(property) is not { } shorthand) return;
            node.AddFirst(new XElement(Xaml + $"Grid.{property}",
                shorthand.Value.Split(',').Select(value => new XElement(Xaml + entry, new XAttribute(dimension, value.Trim())))));
            shorthand.Remove();
        }

        private void BindGlyphs(DependencyObject node)
        {
            if (node is Image { Tag: string glyph } image) LoadGlyph(image, glyph);
            // The shared XAML has no templates in the result card. Walk the
            // logical children before the popup builds their visual containers.
            if (node is Panel panel)
            {
                foreach (var child in panel.Children) BindGlyphs(child);
            }
            else if (node is ContentControl { Content: DependencyObject content }) BindGlyphs(content);
            else if (node is Border { Child: { } child }) BindGlyphs(child);
        }

        private void LoadGlyph(Image image, string glyph)
        {
            var bitmap = new Windows.UI.Xaml.Media.Imaging.BitmapImage();
            image.Source = bitmap;
            var darkGlyph = ReferenceEquals(image, _playIcon) ? !_light : _light;
            var suffix = darkGlyph ? "_light" : "";
            _ = LoadGlyphAsync(bitmap, $"suggestion_{glyph}{suffix}");
        }

        private void WireSharedVisuals()
        {
            var heading = Part<TextBlock>("ResultHeading");
            heading.Text = Text("A song for you", "یه آهنگ برای تو");
            _ = UseCardFont(heading, _header);
            var labels = Part<Grid>("ResultCard");
            var songLabels = FindTextParent(_song, _title);
            _titleVisual = UseCardFont(_title, songLabels);
            _artistVisual = UseCardFont(_artist, songLabels);
            if (FindTextParent(labels, _status) is { } statusParent)
                _ = UseCardFont(_status, statusParent);

            if (_details.Content is StackPanel details && details.Children.OfType<TextBlock>().FirstOrDefault() is { } label)
            {
                label.Text = Text("Details", "جزئیات");
                _ = UseCardFont(label, details);
            }
            if (_play.Content is StackPanel controls) _ = UseCardFont(_playLabel, controls);
            NameButton(_close, Text("Close suggestion", "بستن پیشنهاد"));
            NameButton(_next, Text("Next song suggestion", "پیشنهاد آهنگ بعدی"));
            AutomationProperties.SetName(_seek, Text("Playback position", "موقعیت پخش آهنگ"));
            SetPlayLabel(false);

            if (Application.Current.Resources.TryGetValue("AccentButtonStyle", out var resource) && resource is Style style)
                _play.Style = style;
            else
            {
                var accent = new UISettings().GetColorValue(_light ? UIColorType.AccentDark1 : UIColorType.AccentLight2);
                _play.Background = new SolidColorBrush(accent);
                _play.Foreground = _light ? Ink(255, 255, 255, 255) : Ink(255, 0, 0, 0);
            }
            _playLabel.Foreground = _play.Foreground;
            _cover.ImageOpened += (_, _) => FadeIn(ref _coverTransition, _cover, 0);
            var tint = _light ? Color.FromArgb(255, 249, 249, 249) : Color.FromArgb(255, 44, 44, 44);
            Part<Border>("SharedCardBackdrop").Background = new AcrylicBrush
            {
                BackgroundSource = AcrylicBackgroundSource.HostBackdrop, TintColor = tint,
                TintOpacity = .8, FallbackColor = tint
            };

            _header.RenderTransform = _headerOffset;
            (_titleVisual ?? _title).RenderTransform = _titleOffset;
            (_artistVisual ?? _artist).RenderTransform = _artistOffset;
            Part<Grid>("ResultShadowHost").Loaded += (_, _) => AttachShadow();
        }

        private FrameworkElement UseCardFont(TextBlock label, Panel? parent)
        {
            label.FontFamily = _persian ? StartPanelFonts.Persian : new FontFamily("Segoe UI Variable");
            if (!_persian || parent is null) return label;
            var index = parent.Children.IndexOf(label);
            if (index < 0) return label;
            parent.Children.RemoveAt(index);
            var rendered = StartPanelFonts.Render(label, forcePersian: true);
            Grid.SetRow(rendered, Grid.GetRow(label));
            Grid.SetRowSpan(rendered, Grid.GetRowSpan(label));
            Grid.SetColumn(rendered, Grid.GetColumn(label));
            Grid.SetColumnSpan(rendered, Grid.GetColumnSpan(label));
            rendered.VerticalAlignment = label.VerticalAlignment;
            parent.Children.Insert(index, rendered);
            return rendered;
        }

        private static Panel? FindTextParent(DependencyObject root, TextBlock label)
        {
            if (root is Panel panel)
            {
                foreach (var child in panel.Children)
                {
                    if (ReferenceEquals(child, label) || child.Equals(label)) return panel;
                    if (FindTextParent(child, label) is { } found) return found;
                }
            }
            else if (root is Border { Child: { } child }) return FindTextParent(child, label);
            return null;
        }

        private void FadeIn(ref Storyboard? previous, UIElement target, double from)
        {
            previous?.Stop();
            previous = null;
            if (!_animations || _closing) return;
            var animation = new DoubleAnimation
            {
                From = from, To = 1, Duration = TimeSpan.FromMilliseconds(190),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop, EnableDependentAnimation = true
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, "Opacity");
            previous = new Storyboard();
            previous.Children.Add(animation);
            previous.Begin();
        }

        private static void NameButton(Button button, string label)
        {
            AutomationProperties.SetName(button, label);
            ToolTipService.SetToolTip(button, label);
        }

        private void SetPlayLabel(bool playing)
        {
            _playLabel.Text = playing ? Text("Pause", "مکث") : Text("Play", "پخش");
            AutomationProperties.SetName(_play, _playLabel.Text);
            LoadGlyph(_playIcon, playing ? "pause" : "play");
        }

        private void AttachShadow()
        {
            if (_shadow is not null) return;
            var host = Part<Grid>("ResultShadowHost");
            var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
            var shadow = compositor.CreateDropShadow();
            shadow.Mask = Part<Rectangle>("ResultShadowMask").GetAlphaMask();
            shadow.Opacity = .20f;
            shadow.BlurRadius = 40;
            var visual = _shadow = compositor.CreateSpriteVisual();
            visual.RelativeSizeAdjustment = Vector2.One;
            visual.Shadow = shadow;
            ElementCompositionPreview.SetElementChildVisual(host, visual);
        }

        private void RemoveShadow()
        {
            if (_shadow is not { } visual) return;
            _shadow = null;
            ElementCompositionPreview.SetElementChildVisual(Part<Grid>("ResultShadowHost"), null);
            using var shadow = (DropShadow)visual.Shadow;
            visual.Shadow = null;
            shadow.Mask = null;
            visual.Dispose();
        }

        private void Animate(bool show)
        {
            if (!_animations)
            {
                _scrim.Opacity = show ? 1 : 0;
                if (!show) Finish();
                return;
            }

            _scrimFrom = _scrim.Opacity;
            _animationStart = System.Diagnostics.Stopwatch.GetTimestamp();
            if (!show)
            {
                _card.Visibility = Visibility.Collapsed;
                _arrival.Children.Clear();
            }
            if (_rendering) return;
            CompositionTarget.Rendering += RenderPresentation;
            _rendering = true;
        }

        private void StopRendering()
        {
            if (!_rendering) return;
            CompositionTarget.Rendering -= RenderPresentation;
            _rendering = false;
        }

        private void RenderPresentation(object? sender, object args)
        {
            var age = System.Diagnostics.Stopwatch.GetElapsedTime(_animationStart).TotalSeconds;
            var progress = Math.Clamp(age / (_closing ? .23 : .38), 0, 1);
            _scrim.Opacity = _scrimFrom + ((_closing ? 0 : 1) - _scrimFrom) * MusicCloudBurst.Smooth(progress);
            if (_closing)
            {
                if (progress >= 1) Finish();
                return;
            }
            RevealText(age);
            if (age < 1.12) RenderArrival(age);
            else
            {
                _arrival.Children.Clear();
                StopRendering();
            }
        }

        private void RevealText(double age)
        {
            Reveal(_header, _headerOffset, age - .168);
            Reveal(_titleVisual ?? _title, _titleOffset, age - .213);
            Reveal(_artistVisual ?? _artist, _artistOffset, age - .258);

            static void Reveal(FrameworkElement element, TranslateTransform translation, double elapsed)
            {
                element.Opacity = 1 - Math.Pow(1 - Math.Clamp(elapsed / .24, 0, 1), 3);
                translation.Y = 10 * Math.Pow(1 - Math.Clamp(elapsed / .38, 0, 1), 3);
            }
        }

        private void RenderArrival(double age)
        {
            if (_card.ActualWidth <= 0 || _card.ActualHeight <= 0) return;
            var bounds = _card.TransformToVisual(_overlay).TransformBounds(new Rect(0, 0, _card.ActualWidth, _card.ActualHeight));
            _paths.Update(_cloud, _pointer, bounds);
            var count = MusicSuggestionArrivalPaths.StrandCount;
            while (_strands.Count < count * 3)
            {
                var strand = new Polyline { Stroke = _light ? Ink(255, 0, 0, 0) : Ink(255, 255, 255, 255),
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    StrokeLineJoin = PenLineJoin.Round, IsHitTestVisible = false };
                _strands.Add(strand);
                _arrival.Children.Add(strand);
                var tip = new Ellipse { Fill = strand.Stroke, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
                _strandTips.Add(tip);
                _arrival.Children.Add(tip);
            }

            for (var index = 0; index < count; index++)
            {
                var depth = _paths.Depths[index];
                var delay = .10 * depth;
                var alpha = .23 + .52 * depth;
                var first = index * 2;
                Streak(_strands[index * 3], _strandTips[index * 3], _paths.Curve(first), _paths.Lengths[first],
                    (age - delay) / .40, alpha, .45 + .7 * depth);
                Streak(_strands[index * 3 + 1], _strandTips[index * 3 + 1], _paths.Curve(first + 1), _paths.Lengths[first + 1],
                    (age - .18 - delay) / .48, alpha, .38 + .6 * depth);
                var trace = (age - .40 - delay) / .66;
                var fraction = (index + .5) / count;
                DrawSegment(_strands[index * 3 + 2], _paths.Outline, _paths.OutlineLength,
                    fraction, Math.Min(1, fraction + .12 * trace), trace is >= 0 and < 1 ? alpha * Math.Sin(Math.PI * trace) : 0, .6);
            }
        }

        private static void Streak(Polyline shape, Ellipse tip, ReadOnlySpan<Vector2> points, float length, double time, double alpha, double width) =>
            DrawSegment(shape, points, length, Math.Max(0, (time - .32) / .68), Math.Min(1, time * 1.55),
                time is >= 0 and < 1 ? alpha : 0, width, tip);

        private static void DrawSegment(Polyline shape, ReadOnlySpan<Vector2> points, float length,
            double from, double to, double alpha, double width, Ellipse? tip = null)
        {
            var line = shape.Points;
            line.Clear();
            if (tip is not null) tip.Visibility = Visibility.Collapsed;
            if (alpha <= 0 || to <= from) return;
            shape.Opacity = alpha;
            shape.StrokeThickness = width;
            var lo = (float)(length * from);
            var hi = (float)(length * to);
            var total = 0f;
            for (var i = 1; i < points.Length && total < hi; i++)
            {
                var start = points[i - 1];
                var end = points[i];
                var step = Vector2.Distance(start, end);
                if (step <= 0) continue;
                if (total + step > lo)
                {
                    if (line.Count == 0) AddPoint(Vector2.Lerp(start, end, Math.Max(0, (lo - total) / step)));
                    AddPoint(Vector2.Lerp(start, end, Math.Min(1, (hi - total) / step)));
                }
                total += step;
            }

            if (tip is not null && line.Count != 0)
            {
                var end = line[line.Count - 1];
                tip.Width = tip.Height = width * 2;
                tip.Opacity = alpha;
                Canvas.SetLeft(tip, end.X - width);
                Canvas.SetTop(tip, end.Y - width);
                tip.Visibility = Visibility.Visible;
            }

            void AddPoint(Vector2 point) => line.Add(new Point(point.X, point.Y));
        }
    }
}
