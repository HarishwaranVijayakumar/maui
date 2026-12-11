using System;
using System.Numerics;
using Microsoft.Graphics.Canvas.UI.Xaml;
#if NETFX_CORE
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;
using NativeColors = Windows.UI.Colors;
#else
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using NativeColors = Microsoft.UI.Colors;
#endif

#if MAUI_GRAPHICS_WIN2D
namespace Microsoft.Maui.Graphics.Win2D
#else
namespace Microsoft.Maui.Graphics.Platform
#endif
{
	/// <summary>
	/// A Windows platform view that can be used to host drawings.
	/// </summary>
#if MAUI_GRAPHICS_WIN2D
	public sealed partial class W2DGraphicsView
#else
	public partial class PlatformGraphicsView
#endif
		: UserControl
	{
		private CanvasControl _canvasControl;
		private Canvas _overflowHost;
		private RectF? _overflowSurface;
		private readonly PlatformCanvas _canvas;

		private IDrawable _drawable;
		private RectF _dirty;
		//private bool _resizeDrawable = true;

#if MAUI_GRAPHICS_WIN2D
		public W2DGraphicsView()
#else
		public PlatformGraphicsView()
#endif
		{
			_canvas = new PlatformCanvas();

			Loaded += UserControl_Loaded;
			Unloaded += UserControl_Unloaded;
			SizeChanged += (_, _) =>
			{
				if (GetOverflowBounds != null)
					Invalidate();
			};
		}

		internal Func<IDrawable, RectF, double, RectF?> GetOverflowBounds { get; set; }

		public IDrawable Drawable
		{
			get => _drawable;
			set
			{
				_drawable = value;
				Invalidate();
			}
		}

		public void Invalidate()
		{
			UpdateOverflowSurface();
			_canvasControl?.Invalidate();
		}

		private void UserControl_Loaded(object sender, RoutedEventArgs e)
		{
			_canvasControl = new CanvasControl();
			_canvasControl.Draw += OnDraw;
			Content = _canvasControl;
			Invalidate();
		}

		private void UserControl_Unloaded(object sender, RoutedEventArgs e)
		{
			// Explicitly remove references to allow the Win2D controls to get garbage collected
			if (_canvasControl != null && !_canvasControl.IsLoaded)
			{
				_canvasControl.Draw -= OnDraw;
				_canvasControl.RemoveFromVisualTree();
				if (_overflowHost != null)
				{
					_overflowHost.Children.Clear();
					Content = null;
					_overflowHost = null;
					_overflowSurface = null;
				}
				_canvasControl = null;
			}
		}

		private void UpdateOverflowSurface()
		{
			if (_canvasControl == null || GetOverflowBounds == null)
				return;

			var bounds = GetDrawingBounds((float)ActualWidth, (float)ActualHeight, out var scaleX, out var scaleY);
			_overflowSurface = null;
			double displayScale = (XamlRoot?.RasterizationScale ?? 1) * Math.Max(scaleX, scaleY);
			if (GetOverflowBounds(_drawable, bounds, displayScale) is { } ink)
			{
				bool rtl = FlowDirection == FlowDirection.RightToLeft;
				float left = MathF.Floor(rtl ? bounds.Width - ink.Right * scaleX : ink.Left * scaleX);
				float right = MathF.Ceiling(rtl ? bounds.Width - ink.Left * scaleX : ink.Right * scaleX);
				float top = MathF.Floor(ink.Top * scaleY);
				float bottom = MathF.Ceiling(ink.Bottom * scaleY);
				float width = right - left;
				float height = bottom - top;
				if (width > 0 && height > 0 && float.IsFinite(width) && float.IsFinite(height))
					_overflowSurface = new RectF(left, top, width, height);
			}

			if (_overflowSurface is { } surface)
			{
				if (_overflowHost == null)
				{
					// The Canvas positions the surface without contributing its size to layout.
					Content = null;
					_overflowHost = new Canvas { Background = new SolidColorBrush(NativeColors.Transparent) };
					_canvasControl.IsHitTestVisible = false;
					_overflowHost.Children.Add(_canvasControl);
					Content = _overflowHost;
				}

				_canvasControl.Width = surface.Width;
				_canvasControl.Height = surface.Height;
				Canvas.SetLeft(_canvasControl, surface.Left);
				Canvas.SetTop(_canvasControl, surface.Top);
			}
			else if (_overflowHost != null)
			{
				_overflowHost.Children.Clear();
				_overflowHost = null;
				_canvasControl.ClearValue(WidthProperty);
				_canvasControl.ClearValue(HeightProperty);
				_canvasControl.ClearValue(Canvas.LeftProperty);
				_canvasControl.ClearValue(Canvas.TopProperty);
				_canvasControl.ClearValue(IsHitTestVisibleProperty);
				Content = _canvasControl;
			}
		}

		private static RectF GetDrawingBounds(float actualWidth, float actualHeight, out float scaleX, out float scaleY)
		{
			var logicalWidth = MathF.Round(actualWidth);
			var logicalHeight = MathF.Round(actualHeight);
			if (logicalWidth > 0 && logicalHeight > 0)
			{
				scaleX = actualWidth / logicalWidth;
				scaleY = actualHeight / logicalHeight;
				return new RectF(0, 0, logicalWidth, logicalHeight);
			}

			scaleX = scaleY = 1;
			return new RectF(0, 0, actualWidth, actualHeight);
		}

		private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
		{
			if (_drawable == null)
				return;

			var overflow = _overflowSurface;
			_dirty = GetDrawingBounds(
				(float)(overflow.HasValue ? ActualWidth : sender.ActualWidth),
				(float)(overflow.HasValue ? ActualHeight : sender.ActualHeight),
				out float adjustedScaleX, out float adjustedScaleY);

			PlatformGraphicsService.ThreadLocalCreator = sender;
			try
			{
				_canvas.Session = args.DrawingSession;
				_canvas.CanvasSize = new global::Windows.Foundation.Size(_dirty.Width, _dirty.Height);

				// Apply adjusted scale via PlatformCanvas (not DrawingSession.Transform directly)
				// so the scale is tracked in CurrentState.Matrix, allowing any transforms applied
				// by the drawable to chain correctly on top of it. This maps the rounded logical
				// dimensions back to exact physical dimensions, filling the view edge-to-edge
				// without sub-pixel gaps. Uses epsilon to skip near-identity scales from
				// double-to-float precision loss.
				const float scaleEpsilon = 0.0001f;
				if (MathF.Abs(adjustedScaleX - 1f) > scaleEpsilon || MathF.Abs(adjustedScaleY - 1f) > scaleEpsilon)
				{
					_canvas.Scale(adjustedScaleX, adjustedScaleY);
				}

				if (FlowDirection == FlowDirection.RightToLeft)
				{
					_canvas.ConcatenateTransform(
						Matrix3x2.CreateScale(-1, 1) *
						Matrix3x2.CreateTranslation(_dirty.Width, 0));
				}

				if (overflow is { } surface)
					_canvas.ConcatenateTransform(Matrix3x2.CreateTranslation(-surface.Left, -surface.Top));

				_drawable.Draw(_canvas, _dirty);
			}
			finally
			{
				try
				{
					_canvas.ResetState();
				}
				finally
				{
					_canvas.Session = null;
					PlatformGraphicsService.ThreadLocalCreator = null;
				}
			}
		}
	}
}
