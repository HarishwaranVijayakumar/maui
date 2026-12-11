using System;
using System.Diagnostics.CodeAnalysis;
using CoreGraphics;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Graphics.Platform;
using ObjCRuntime;
using UIKit;

namespace Microsoft.Maui.Platform
{
	public class MauiShapeView : PlatformGraphicsView, IUIViewLifeCycleEvents
	{
		[UnconditionalSuppressMessage("Memory", "MEM0002", Justification = "The overflow surface is a subview owned by this view.")]
		OverflowView? _overflowView;

		public MauiShapeView()
		{
			BackgroundColor = UIColor.Clear;
		}

		[UnconditionalSuppressMessage("Memory", "MEM0002", Justification = IUIViewLifeCycleEvents.UnconditionalSuppressMessage)]
		EventHandler? _movedToWindow;
		event EventHandler IUIViewLifeCycleEvents.MovedToWindow
		{
			add => _movedToWindow += value;
			remove => _movedToWindow -= value;
		}

		public override void MovedToWindow()
		{
			base.MovedToWindow();
			if (Drawable is ShapeDrawable { DrawsOverflow: true })
				SetNeedsLayout();
			_movedToWindow?.Invoke(this, EventArgs.Empty);
		}

		internal void InvalidateShapeDrawing()
		{
			if (_overflowView is not null || Drawable is ShapeDrawable { DrawsOverflow: true })
				SetNeedsLayout();
			InvalidateDrawable();
		}

		public override void LayoutSubviews()
		{
			base.LayoutSubviews();
			var bounds = new RectF(0, 0, (float)Bounds.Width, (float)Bounds.Height);
			if (Drawable is not ShapeDrawable drawable ||
				drawable.GetOverflowBounds(bounds, (double)ContentScaleFactor) is not { } ink)
			{
				if (_overflowView is not null)
				{
					RemoveOverflowView();
					InvalidateDrawable();
				}
				return;
			}

			if (_overflowView is null)
			{
				_overflowView = new OverflowView();
				AddSubview(_overflowView);
				InvalidateDrawable();
			}

			bool rtl = EffectiveUserInterfaceLayoutDirection == UIUserInterfaceLayoutDirection.RightToLeft;
			_overflowView.SemanticContentAttribute = rtl ? UISemanticContentAttribute.ForceRightToLeft : UISemanticContentAttribute.ForceLeftToRight;
			_overflowView.Frame = new CGRect(rtl ? bounds.Width - ink.Right : ink.Left, ink.Top, ink.Width, ink.Height);
			_overflowView.UpdateDrawing(drawable, bounds, ink.Location, PatternPhase);
		}

		public override void Draw(CGRect rect)
		{
			if (_overflowView is null)
				base.Draw(rect);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				RemoveOverflowView();
			base.Dispose(disposing);
		}

		void RemoveOverflowView()
		{
			var view = _overflowView;
			_overflowView = null;
			view?.RemoveFromSuperview();
			view?.Dispose();
		}

		sealed class OverflowView : PlatformGraphicsView
		{
			CGSize _patternPhase;

			internal OverflowView() : base(drawable: new OverflowDrawing())
			{
				BackgroundColor = UIColor.Clear;
				Opaque = false;
				UserInteractionEnabled = false;
			}

			protected override CGSize PatternPhase => _patternPhase;

			internal void UpdateDrawing(ShapeDrawable shape, RectF bounds, PointF origin, CGSize patternPhase)
			{
				_patternPhase = patternPhase;
				var drawing = (OverflowDrawing)Drawable;
				drawing.Shape = shape;
				drawing.Bounds = bounds;
				drawing.Origin = origin;
				InvalidateDrawable();
			}
		}

		sealed class OverflowDrawing : IDrawable
		{
			internal ShapeDrawable? Shape;
			internal RectF Bounds;
			internal PointF Origin;

			public void Draw(ICanvas canvas, RectF dirtyRect)
			{
				canvas.SaveState();
				try
				{
					canvas.Translate(-Origin.X, -Origin.Y);
					Shape?.Draw(canvas, Bounds);
				}
				finally
				{
					canvas.RestoreState();
				}
			}
		}
	}
}