using System;
using System.Numerics;

namespace Microsoft.Maui.Graphics
{
	public class ShapeDrawable : IDrawable
	{
		WeakReference<IShapeView>? _shapeView;
		public ShapeDrawable()
		{

		}

		public ShapeDrawable(IShapeView? shape)
		{
			UpdateShapeView(shape);
		}

		internal IShapeView? ShapeView
		{
			get => _shapeView is not null && _shapeView.TryGetTarget(out var d) ? d : null;
			set
			{
				if (value is null)
				{
					_shapeView = null;
					return;
				}

				_shapeView = new(value);
			}
		}

		internal WindingMode WindingMode { get; set; }
		internal Matrix3x2? RenderTransform { get; set; }
		internal bool AllowOverflow { get; set; }
		internal bool DrawsOverflow => AllowOverflow && RenderTransform is { IsIdentity: false };

		public void UpdateShapeView(IShapeView? shape)
		{
			ShapeView = shape;
		}

		public void UpdateWindingMode(WindingMode windingMode)
		{
			WindingMode = windingMode;
		}

		public void UpdateRenderTransform(Matrix3x2? renderTransform)
		{
			RenderTransform = renderTransform;
		}

		public void Draw(ICanvas canvas, RectF dirtyRect)
		{
			var path = GetPath(dirtyRect);
			if (path == null)
				return;

			// Draw fill first, then stroke on top to ensure stroke is fully visible
			DrawFillPath(canvas, dirtyRect, path);
			DrawStrokePath(canvas, dirtyRect, path);
		}

		PathF? GetPath(RectF bounds)
		{
			var path = ShapeView?.Shape?.PathForBounds(bounds);
			if (RenderTransform is { } transform)
				path?.Transform(transform);
			return path;
		}

#if IOS || MACCATALYST || WINDOWS
		internal RectF? GetOverflowBounds(RectF layoutBounds, double displayScale)
		{
			if (!DrawsOverflow || layoutBounds.IsEmpty)
				return null;

			using var path = GetPath(layoutBounds);
			if (path is null || path.Count == 0)
				return null;

			float padding = 1;
			if (ShapeView is { Stroke: not null, StrokeThickness: > 0 } shape)
			{
				float extent = shape.StrokeLineJoin == LineJoin.Miter ? shape.StrokeMiterLimit : 1;
				if (shape.StrokeLineCap == LineCap.Square)
					extent = MathF.Max(extent, MathF.Sqrt(2));
				padding += (float)shape.StrokeThickness / 2 * MathF.Max(1, extent);
			}

			var bounds = path.Bounds.Inflate(padding, padding);
			if (layoutBounds.Contains(bounds) || !float.IsFinite(bounds.Right) || !float.IsFinite(bounds.Bottom))
				return null;

			// Limit the extra backing allocation in device pixels. Oversized transforms can
			// still draw into the original surface instead of creating an enormous texture.
			double width = Math.Ceiling(bounds.Width * displayScale) + 2;
			double height = Math.Ceiling(bounds.Height * displayScale) + 2;
			if (width <= 8192 && height <= 8192 && width * height <= 16_777_216)
				return bounds;

			System.Diagnostics.Debug.WriteLine("Path render transform overflow exceeds the drawing surface budget.");
			return null;
		}
#endif

		void DrawStrokePath(ICanvas canvas, RectF dirtyRect, PathF path)
		{
			if (ShapeView == null || ShapeView.Shape == null || ShapeView.StrokeThickness <= 0 || ShapeView.Stroke == null)
				return;

			canvas.SaveState();

			// Set StrokeThickness
			float strokeThickness = (float)ShapeView.StrokeThickness;
			canvas.StrokeSize = strokeThickness;

			// Set Stroke
			var stroke = ShapeView.Stroke;

			// TODO: Add Paint support for Stroke in Microsoft.Maui.Graphics for Windows
			canvas.StrokeColor = stroke.ToColor();

			// Set StrokeLineCap
			var strokeLineCap = ShapeView.StrokeLineCap;
			canvas.StrokeLineCap = strokeLineCap;

			// Set StrokeLineJoin
			var strokeLineJoin = ShapeView.StrokeLineJoin;
			canvas.StrokeLineJoin = strokeLineJoin;

			// Set StrokeDashPattern
			var strokeDashPattern = ShapeView.StrokeDashPattern;
			canvas.StrokeDashPattern = strokeDashPattern;

			// Set StrokeDashOffset	
			var strokeDashOffset = ShapeView.StrokeDashOffset;
			canvas.StrokeDashOffset = strokeDashOffset;

			// Set StrokeMiterLimit
			var strokeMiterLimit = ShapeView.StrokeMiterLimit;
			canvas.MiterLimit = strokeMiterLimit;

			// Use SetFillPaint to configure gradient state (shader/CGGradient)
			// which PlatformDrawPath will apply to the stroke rendering.
			// Use path.Bounds so the gradient maps to the shape geometry,
			// not the full dirty rect (which would misalign gradients on
			// shapes that don't fill the entire view).
			canvas.SetFillPaint(stroke, path.Bounds);
			canvas.DrawPath(path);

			canvas.RestoreState();
		}

		void DrawFillPath(ICanvas canvas, RectF dirtyRect, PathF path)
		{
			if (ShapeView == null || ShapeView.Shape == null)
				return;

			canvas.SaveState();

			canvas.FillColor = Colors.Transparent;

			ClipPath(canvas, path);

			// Set Fill
			var fillPaint = ShapeView.Fill ?? ShapeView.Background;

			if (fillPaint != null)
				canvas.SetFillPaint(fillPaint, dirtyRect);

			canvas.FillPath(path);

			canvas.RestoreState();
		}

		void ClipPath(ICanvas canvas, PathF path)
		{
			canvas.ClipPath(path, WindingMode);
		}
	}
}