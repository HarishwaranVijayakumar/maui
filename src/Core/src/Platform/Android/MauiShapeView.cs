using Android.Content;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Platform;

namespace Microsoft.Maui.Platform
{
	public class MauiShapeView : PlatformGraphicsView
	{
		bool _originalClipToOutline;

		public MauiShapeView(Context? context) : base(context)
		{
			ClipToOutline = true;
		}

		internal override float GetDisplayDensity() => Context!.GetDisplayDensity();

		internal void UpdateOverflow()
		{
			bool overflow = Drawable is ShapeDrawable { DrawsOverflow: true };
			if (AllowDrawingOverflow == overflow)
				return;

			if (overflow)
				_originalClipToOutline = ClipToOutline;

			ClipToOutline = !overflow && _originalClipToOutline;
			AllowDrawingOverflow = overflow;
		}
	}
}