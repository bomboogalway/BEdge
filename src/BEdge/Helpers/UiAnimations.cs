using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace BEdge.Helpers
{
    /// <summary>
    /// Lightweight WPF animation helpers using standard Cubic/Quartic/Back easing curves.
    /// Safe to invoke before layout or on elements with existing/frozen transforms.
    /// </summary>
    public static class UiAnimations
    {
        public static bool Enabled { get; set; } = true;

        private static (ScaleTransform scale, TranslateTransform translate) EnsureCompositeTransform(FrameworkElement el, bool setCenterOrigin)
        {
            if (setCenterOrigin && el.RenderTransformOrigin == new Point(0, 0))
                el.RenderTransformOrigin = new Point(0.5, 0.5);

            if (el.RenderTransform is TransformGroup group
                && !group.IsFrozen
                && group.Children.Count >= 2
                && group.Children[0] is ScaleTransform existingScale
                && !existingScale.IsFrozen
                && group.Children[1] is TranslateTransform existingTranslate
                && !existingTranslate.IsFrozen)
            {
                return (existingScale, existingTranslate);
            }

            double initScaleX = 1.0, initScaleY = 1.0;
            if (el.RenderTransform is ScaleTransform singleScale)
            {
                initScaleX = singleScale.ScaleX;
                initScaleY = singleScale.ScaleY;
            }
            else if (el.RenderTransform is TransformGroup oldGroup && oldGroup.Children.Count > 0 && oldGroup.Children[0] is ScaleTransform oldScale)
            {
                initScaleX = oldScale.ScaleX;
                initScaleY = oldScale.ScaleY;
            }

            var scale = new ScaleTransform(initScaleX, initScaleY);
            var translate = new TranslateTransform(0, 0);
            var tg = new TransformGroup();
            tg.Children.Add(scale);
            tg.Children.Add(translate);
            el.RenderTransform = tg;
            return (scale, translate);
        }

        public static void SlideFadeIn(FrameworkElement el, double fromX = 24, double fromY = 0, int durationMs = 240, int delayMs = 0)
        {
            if (el == null) return;
            var (_, translate) = EnsureCompositeTransform(el, setCenterOrigin: true);
            if (!Enabled)
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                translate.BeginAnimation(TranslateTransform.XProperty, null);
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                el.Opacity = 1;
                translate.X = 0;
                translate.Y = 0;
                return;
            }

            var delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs));
            var duration = TimeSpan.FromMilliseconds(Math.Max(60, durationMs));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            el.BeginAnimation(UIElement.OpacityProperty, null);
            el.Opacity = 0;

            var fade = new DoubleAnimation(0, 1, duration)
            {
                BeginTime = delay,
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            };
            el.BeginAnimation(UIElement.OpacityProperty, fade);

            translate.BeginAnimation(TranslateTransform.XProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.X = fromX;
            translate.Y = fromY;

            if (Math.Abs(fromX) > 0.01)
            {
                translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(fromX, 0, duration)
                {
                    BeginTime = delay,
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                });
            }
            if (Math.Abs(fromY) > 0.01)
            {
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(fromY, 0, duration)
                {
                    BeginTime = delay,
                    EasingFunction = ease,
                    FillBehavior = FillBehavior.HoldEnd
                });
            }
        }

        public static void StaggerReveal(IEnumerable<FrameworkElement> elements, int delayStepMs = 50, double fromY = 12, int durationMs = 240)
        {
            if (elements == null) return;
            int idx = 0;
            foreach (var el in elements)
            {
                if (el == null || el.Visibility != Visibility.Visible) continue;
                SlideFadeIn(el, 0, fromY, durationMs, idx * delayStepMs);
                idx++;
            }
        }

        public static void PopScale(FrameworkElement el, double fromScale = 0.94, int durationMs = 200)
        {
            if (el == null || !Enabled) return;
            var (scale, _) = EnsureCompositeTransform(el, setCenterOrigin: true);
            var duration = TimeSpan.FromMilliseconds(Math.Max(60, durationMs));
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = ease });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = ease });
        }

        public static void AnimateProgress(ProgressBar bar, double toValue, int durationMs = 320)
        {
            if (bar == null) return;
            double clamped = Math.Max(bar.Minimum, Math.Min(bar.Maximum, toValue));
            if (!Enabled)
            {
                bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, null);
                bar.Value = clamped;
                return;
            }
            var anim = new DoubleAnimation(clamped, TimeSpan.FromMilliseconds(Math.Max(60, durationMs)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            bar.BeginAnimation(System.Windows.Controls.Primitives.RangeBase.ValueProperty, anim);
        }

        public static void AnimateScaleX(FrameworkElement el, double toScaleX, int durationMs = 340)
        {
            if (el == null) return;
            var (scale, _) = EnsureCompositeTransform(el, setCenterOrigin: false);
            double clamped = Math.Max(0, Math.Min(1, toScaleX));
            if (durationMs <= 0 || !Enabled)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.ScaleX = clamped;
                return;
            }
            var anim = new DoubleAnimation(clamped, TimeSpan.FromMilliseconds(Math.Max(60, durationMs)))
            {
                EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut }
            };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        }

        public static void SetPulse(FrameworkElement el, bool active, double minOpacity = 0.28, double maxOpacity = 0.85, double maxScale = 1.18, int durationMs = 1100)
        {
            if (el == null) return;
            var (scale, _) = EnsureCompositeTransform(el, setCenterOrigin: true);

            if (!active || !Enabled)
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                el.Opacity = 1.0;
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
                return;
            }

            var dur = TimeSpan.FromMilliseconds(Math.Max(250, durationMs));
            var ease = new SineEase { EasingMode = EasingMode.EaseInOut };

            el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(minOpacity, maxOpacity, dur)
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = ease
            });

            if (Math.Abs(maxScale - 1.0) > 0.001)
            {
                var sx = new DoubleAnimation(1.0, maxScale, dur)
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = ease
                };
                var sy = sx.Clone();
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
            }
        }

        public static void SetSpin(FrameworkElement el, bool active, int durationMs = 1100)
        {
            if (el == null) return;
            el.RenderTransformOrigin = new Point(0.5, 0.5);

            RotateTransform rotate;
            if (el.RenderTransform is RotateTransform existing && !existing.IsFrozen)
            {
                rotate = existing;
            }
            else
            {
                rotate = new RotateTransform(0);
                el.RenderTransform = rotate;
            }

            if (!active)
            {
                rotate.BeginAnimation(RotateTransform.AngleProperty, null);
                rotate.Angle = 0;
                return;
            }

            rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(Math.Max(300, durationMs)))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
        }

        public static void RevealSection(FrameworkElement el, bool show, double fromY = -8)
        {
            if (el == null) return;
            if (show)
            {
                bool wasHidden = el.Visibility != Visibility.Visible;
                el.Visibility = Visibility.Visible;
                if (wasHidden)
                    SlideFadeIn(el, 0, fromY, 220);
            }
            else
            {
                el.Visibility = Visibility.Collapsed;
            }
        }

        public static void ResetWindowTransform(FrameworkElement shell, ScaleTransform scale, TranslateTransform translate)
        {
            if (shell != null)
            {
                shell.BeginAnimation(UIElement.OpacityProperty, null);
                shell.Opacity = 1.0;
            }
            if (scale != null)
            {
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                scale.ScaleX = 1.0;
                scale.ScaleY = 1.0;
            }
            if (translate != null)
            {
                translate.BeginAnimation(TranslateTransform.XProperty, null);
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                translate.X = 0.0;
                translate.Y = 0.0;
            }
        }

        public static void AnimateWindowMinimize(FrameworkElement shell, ScaleTransform scale, TranslateTransform translate, Action onCompleted)
        {
            if (shell == null || scale == null || translate == null || !Enabled)
            {
                ResetWindowTransform(shell, scale, translate);
                onCompleted?.Invoke();
                return;
            }

            double startOpacity = shell.Opacity;
            double startScaleX = scale.ScaleX;
            double startScaleY = scale.ScaleY;
            double startY = translate.Y;

            var duration = TimeSpan.FromMilliseconds(180);
            var ease = new QuarticEase { EasingMode = EasingMode.EaseIn };

            var fade = new DoubleAnimation(startOpacity, 0.0, duration)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            };
            fade.Completed += (_, __) => onCompleted?.Invoke();

            shell.BeginAnimation(UIElement.OpacityProperty, fade);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(startScaleX, 0.82, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(startScaleY, 0.82, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(startY, 64.0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        }

        public static void AnimateWindowRestore(FrameworkElement shell, ScaleTransform scale, TranslateTransform translate, Action onCompleted = null)
        {
            if (shell == null || scale == null || translate == null || !Enabled)
            {
                ResetWindowTransform(shell, scale, translate);
                onCompleted?.Invoke();
                return;
            }

            ResetWindowTransform(shell, scale, translate);
            shell.Opacity = 0.0;
            scale.ScaleX = 0.84;
            scale.ScaleY = 0.84;
            translate.Y = 56.0;

            var fadeDur = TimeSpan.FromMilliseconds(200);
            var motionDur = TimeSpan.FromMilliseconds(260);
            var fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };
            var motionEase = new QuinticEase { EasingMode = EasingMode.EaseOut };

            shell.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, fadeDur) { EasingFunction = fadeEase, FillBehavior = FillBehavior.HoldEnd });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.84, 1.0, motionDur) { EasingFunction = motionEase, FillBehavior = FillBehavior.HoldEnd });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, 1.0, motionDur) { EasingFunction = motionEase, FillBehavior = FillBehavior.HoldEnd });

            var move = new DoubleAnimation(56.0, 0.0, motionDur) { EasingFunction = motionEase, FillBehavior = FillBehavior.HoldEnd };
            move.Completed += (_, __) =>
            {
                if (onCompleted != null) onCompleted();
                else ResetWindowTransform(shell, scale, translate);
            };
            translate.BeginAnimation(TranslateTransform.YProperty, move);
        }

        public static void AnimateWindowMaximizeTransition(FrameworkElement shell, ScaleTransform scale, TranslateTransform translate, bool expanding, Action onCompleted = null)
        {
            if (shell == null || scale == null || translate == null || !Enabled)
            {
                ResetWindowTransform(shell, scale, translate);
                onCompleted?.Invoke();
                return;
            }

            ResetWindowTransform(shell, scale, translate);

            double fromScale = expanding ? 0.96 : 1.018;
            double fromY = expanding ? 10.0 : -8.0;
            double fromOpacity = expanding ? 0.86 : 0.88;
            var duration = TimeSpan.FromMilliseconds(expanding ? 210 : 190);
            var ease = new QuinticEase { EasingMode = EasingMode.EaseOut };

            shell.Opacity = fromOpacity;
            scale.ScaleX = fromScale;
            scale.ScaleY = fromScale;
            translate.Y = fromY;

            shell.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(fromOpacity, 1.0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(fromScale, 1.0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });

            var move = new DoubleAnimation(fromY, 0.0, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd };
            move.Completed += (_, __) =>
            {
                if (onCompleted != null) onCompleted();
                else ResetWindowTransform(shell, scale, translate);
            };
            translate.BeginAnimation(TranslateTransform.YProperty, move);
        }
    }
}
