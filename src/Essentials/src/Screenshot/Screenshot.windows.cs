using System;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Maui.ApplicationModel;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Microsoft.Maui.Media
{
	partial class ScreenshotImplementation : IPlatformScreenshot, IScreenshot, IViewScreenshot
	{
#nullable enable annotations
		[ThreadStatic]
		static SemaphoreSlim? renderGate;
#nullable restore

		public bool IsCaptureSupported =>
			true;

		public Task<IScreenshotResult> CaptureAsync()
		{
			var element = WindowStateManager.Default.GetActiveWindow(true);

			return CaptureAsync(element);
		}

		public Task<IScreenshotResult> CaptureAsync(Window window) =>
			CaptureAsync(window.Content);

		public async Task<IScreenshotResult> CaptureAsync(UIElement element)
		{
			if (element is WebView2 webView)
			{
				InMemoryRandomAccessStream stream = new();
				await webView.CoreWebView2.CapturePreviewAsync(Web.WebView2.Core.CoreWebView2CapturePreviewImageFormat.Png, stream);

				BitmapDecoder decoder = await BitmapDecoder.CreateAsync(stream);
				PixelDataProvider provider = await decoder.GetPixelDataAsync();
				byte[] byteArray = provider.DetachPixelData();

				return new ScreenshotResult((int)decoder.PixelWidth, (int)decoder.PixelHeight, byteArray, decoder.DpiX, decoder.DpiY);
			}
			else
			{
				var bmp = new RenderTargetBitmap();

				await RenderAsync(bmp, element);

				// get the view information first
				var width = bmp.PixelWidth;
				var height = bmp.PixelHeight;

				// then potentially move to a different thread
				IBuffer pixels = await bmp.GetPixelsAsync().AsTask().ConfigureAwait(false);

				return new ScreenshotResult(width, height, pixels);
			}
		}

		static async Task RenderAsync(RenderTargetBitmap bitmap, UIElement element)
		{
			// Overlapping captures on this UI thread can render the same subtree.
			var gate = renderGate ??= new SemaphoreSlim(1, 1);
			await gate.WaitAsync();
			try
			{
				var original = element?.RasterizationScale ?? 1;
				var adjusted = original / GetCaptureScale(element);
				if (adjusted == original || !(adjusted is > 0 and <= float.MaxValue))
				{
					await bitmap.RenderAsync(element);
					return;
				}

				// WinUI sizes the bitmap independently of the on-screen glyph resolution.
				element.RasterizationScale = adjusted;
				try
				{
					await bitmap.RenderAsync(element);
				}
				finally
				{
					// Restore on the UI thread, unless the app set a new value during capture.
					if (element.RasterizationScale == adjusted)
						element.RasterizationScale = original;
				}
			}
			finally
			{
				gate.Release();
			}
		}

		static double GetCaptureScale(UIElement element)
		{
			if (element?.XamlRoot is null || element.TransformToVisual(null) is not MatrixTransform transform)
			{
				return 1;
			}

			var matrix = transform.Matrix;
			var scaleX = Math.Sqrt(matrix.M11 * matrix.M11 + matrix.M12 * matrix.M12);
			var scaleY = Math.Sqrt(matrix.M21 * matrix.M21 + matrix.M22 * matrix.M22);
			// Use the less compressed axis to avoid a large rasterization increase for nonuniform transforms.
			var scale = Math.Max(scaleX, scaleY);
			return scale is > 1e-6 and < 1 - 1e-6 ? scale : 1;
		}

#nullable enable annotations
		public Task<IScreenshotResult?> CaptureViewAsync(object platformView) =>
			platformView is UIElement element ? CaptureAsync(element)! : Task.FromResult<IScreenshotResult?>(null);
#nullable restore
	}

	partial class ScreenshotResult
	{
		readonly double _dpiX;
		readonly double _dpiY;
		readonly byte[] _bytes;

		internal ScreenshotResult(int width, int height, byte[] bytes, double dpiX, double dpiY)
		{
			Width = width;
			Height = height;
			_bytes = bytes;
			_dpiX = dpiX;
			_dpiY = dpiY;
		}

		public ScreenshotResult(int width, int height, IBuffer pixels)
		{
			Width = width;
			Height = height;
			_bytes = pixels.ToArray() ?? throw new ArgumentNullException(nameof(pixels));
			_dpiX = 96;
			_dpiY = 96;
		}

		async Task<Stream> PlatformOpenReadAsync(ScreenshotFormat format, int quality)
		{
			var ms = new InMemoryRandomAccessStream();
			await EncodeAsync(format, ms).ConfigureAwait(false);
			return ms.AsStreamForRead();
		}

		Task PlatformCopyToAsync(Stream destination, ScreenshotFormat format, int quality)
		{
			var ms = destination.AsRandomAccessStream();
			return EncodeAsync(format, ms);
		}

		Task<byte[]> PlatformToPixelBufferAsync() =>
			Task.FromResult(_bytes);

		async Task EncodeAsync(ScreenshotFormat format, IRandomAccessStream ms)
		{
			var f = ToBitmapEncoder(format);

			var encoder = await BitmapEncoder.CreateAsync(f, ms).AsTask().ConfigureAwait(false);
			encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, (uint)Width, (uint)Height, _dpiX, _dpiY, _bytes);
			await encoder.FlushAsync().AsTask().ConfigureAwait(false);
		}

		static Guid ToBitmapEncoder(ScreenshotFormat format) =>
			format switch
			{
				ScreenshotFormat.Jpeg => BitmapEncoder.JpegEncoderId,
				ScreenshotFormat.Png => BitmapEncoder.PngEncoderId,
				_ => throw new ArgumentOutOfRangeException(nameof(format))
			};
	}
}
