#nullable disable
using Microsoft.Maui.Controls.Platform;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.Graphics;

namespace Microsoft.Maui.Controls.Handlers
{
	public partial class PathHandler
	{
		public static void MapShape(IShapeViewHandler handler, Path path) => UpdatePath(handler, path);

		public static void MapData(IShapeViewHandler handler, Path path) => UpdatePath(handler, path);

		static void UpdatePath(IShapeViewHandler handler, Path path)
		{
			handler.PlatformView?.UpdatePath(path);
			handler.UpdateValue(nameof(Path.RenderTransform));
		}

		public static void MapRenderTransform(IShapeViewHandler handler, Path path)
		{
			IDrawable drawable = handler.PlatformView?.Drawable;

			if (drawable == null)
				return;

			if (drawable is ShapeDrawable shapeDrawable)
			{
				shapeDrawable.AllowOverflow = true;
				shapeDrawable.UpdateRenderTransform(path.RenderTransform?.Value.ToMatrix3X2());
			}

			handler.PlatformView?.InvalidateShape(path);
		}
	}
}