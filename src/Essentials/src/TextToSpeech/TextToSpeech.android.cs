using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Android.App;
using Android.Speech.Tts;
using Microsoft.Maui.ApplicationModel;
using AndroidTextToSpeech = Android.Speech.Tts.TextToSpeech;
using Debug = System.Diagnostics.Debug;
using JavaLocale = Java.Util.Locale;

namespace Microsoft.Maui.Media
{
	partial class TextToSpeechImplementation : ITextToSpeech
	{
		const int maxSpeechInputLengthDefault = 4000;

		WeakReference<TextToSpeechInternalImplementation> textToSpeechRef = null;

		TextToSpeechInternalImplementation GetTextToSpeech()
		{
			if (textToSpeechRef == null || !textToSpeechRef.TryGetTarget(out var tts))
			{
				tts = new TextToSpeechInternalImplementation();
				textToSpeechRef = new WeakReference<TextToSpeechInternalImplementation>(tts);
			}

			return tts;
		}

		Task<bool> PlatformSpeakAsync(string text, SpeechOptions options, CancellationToken cancelToken)
		{
			var textToSpeech = GetTextToSpeech();
			if (textToSpeech == null)
				throw new PlatformNotSupportedException("Unable to start text-to-speech engine, not supported on device.");

			var max = maxSpeechInputLengthDefault;
			if (OperatingSystem.IsAndroidVersionAtLeast(18))
				max = AndroidTextToSpeech.MaxSpeechInputLength;

			return textToSpeech.SpeakAsync(text, max, options, cancelToken);
		}

		Task<IEnumerable<Locale>> PlatformGetLocalesAsync()
		{
			var textToSpeech = GetTextToSpeech();
			if (textToSpeech == null)
				throw new PlatformNotSupportedException("Unable to start text-to-speech engine, not supported on device.");

			return textToSpeech.GetLocalesAsync();
		}
	}

	class TextToSpeechInternalImplementation : Java.Lang.Object, AndroidTextToSpeech.IOnInitListener
	{
		AndroidTextToSpeech tts;
		TaskCompletionSource<bool> tcsInitialize;
		SpeechProgressListener progressListener;

		Task<bool> Initialize()
		{
			if (tcsInitialize != null && tts != null)
				return tcsInitialize.Task;

			tcsInitialize = new TaskCompletionSource<bool>();
			try
			{
				// set up the TextToSpeech object
				tts = new AndroidTextToSpeech(Application.Context, this);
			}
			catch (Exception e)
			{
				tcsInitialize.TrySetException(e);
			}

			return tcsInitialize.Task;
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				tts?.Stop();
				tts?.Shutdown();
				tts = null;
				progressListener?.Dispose();
				progressListener = null;
			}

			base.Dispose(disposing);
		}

		public async Task<bool> SpeakAsync(string text, int max, SpeechOptions options, CancellationToken cancelToken)
		{
			await Initialize();

			if (cancelToken.IsCancellationRequested)
				return false;

			if (progressListener is null)
			{
				var listener = new SpeechProgressListener();
				if (tts.SetOnUtteranceProgressListener(listener) != OperationResult.Success)
				{
					listener.Dispose();
					throw new InvalidOperationException("Unable to register the text-to-speech progress listener.");
				}
				progressListener = listener;
			}

			if (!string.IsNullOrWhiteSpace(options?.Locale?.Language))
			{
				var language = options.Locale.Language;
				var country = options.Locale.Country;
				JavaLocale locale;
				if (OperatingSystem.IsAndroidVersionAtLeast(36))
					locale = string.IsNullOrWhiteSpace(country) ? JavaLocale.Of(language) : JavaLocale.Of(language, country);
				else
					locale = string.IsNullOrWhiteSpace(country) ? new JavaLocale(language) : new JavaLocale(language, country);

				tts.SetLanguage(locale);
			}
			else
			{
				SetDefaultLanguage();
			}
			// Set the voice if specified, otherwise use the voice that based on the selected/default language
			if (!string.IsNullOrEmpty(options?.Locale?.Id) && tts?.Voices is not null)
			{
				var voice = tts.Voices.FirstOrDefault(v => v.Name == options.Locale.Id);
				if (voice is not null)
				{				
					tts.SetVoice(voice);
				}
			}

			if (options?.Pitch.HasValue ?? false)
				tts.SetPitch(options.Pitch.Value);
			else
				tts.SetPitch(TextToSpeechImplementation.PitchDefault);

			if (options?.Rate.HasValue ?? false)
				tts.SetSpeechRate((float)options.Rate);
			else
				tts.SetSpeechRate(1.0f);

			var parts = TextToSpeech.SplitSpeak(text, max);

			var requestId = Guid.NewGuid().ToString();
			var chunkIds = parts.Select((_, index) => $"{requestId}.{index}").ToArray();
			var request = new SpeechRequest(chunkIds);
			using var registration = cancelToken.Register(() => request.Completion.TrySetResult(false));
			progressListener.SetRequest(request);
			var submitted = false;
			var completed = false;
			try
			{
				for (var i = 0; i < parts.Count && !request.Completion.Task.IsCompleted; i++)
				{
					var map = new Dictionary<string, string>(StringComparer.Ordinal)
					{
						{ AndroidTextToSpeech.Engine.KeyParamUtteranceId, chunkIds[i] }
					};

					if (options?.Volume is float volume)
						map.Add(AndroidTextToSpeech.Engine.KeyParamVolume, volume.ToString(CultureInfo.InvariantCulture));

					// Flush on the first entry only, then append the remaining chunks.
					submitted = true;
#pragma warning disable CS0618
					var result = tts.Speak(parts[i], i == 0 ? QueueMode.Flush : QueueMode.Add, map);
#pragma warning restore CS0618
					if (result != OperationResult.Success)
						request.Completion.TrySetException(new InvalidOperationException($"Unable to queue text-to-speech chunk: {result}."));
				}

				completed = await request.Completion.Task;
				return completed;
			}
			finally
			{
				progressListener.SetRequest(null);
				if (submitted && !completed && tts.Stop() != OperationResult.Success)
					Debug.WriteLine("Unable to stop the text-to-speech engine.");
			}
		}

		public void OnInit(OperationResult status)
		{
			if (status == OperationResult.Success)
				tcsInitialize.TrySetResult(true);
			else
				tcsInitialize.TrySetException(new ArgumentException("Failed to initialize Text to Speech engine."));
		}

		public async Task<IEnumerable<Locale>> GetLocalesAsync()
		{
			await Initialize();

			try
			{	
				// Attempt to use the new API to get the voices and their locales, a.Name is the voice's identifier
				return tts.Voices.Select(a => new Locale( a.Locale.Language, a.Locale.Country, a.Locale.DisplayName, a.Name));
			}
			catch (Exception ex)
			{
				Debug.WriteLine("Unable to query language on new API, attempting older api: " + ex);
			}

			return JavaLocale.GetAvailableLocales()
				.Where(IsLocaleAvailable)
				.Select(l => new Locale(l.Language, l.Country, l.DisplayName, string.Empty))
				.GroupBy(c => c.ToString())
				.Select(g => g.First());
		}

		bool IsLocaleAvailable(JavaLocale l)
		{
			try
			{
				var r = tts.IsLanguageAvailable(l);
				return
					r == LanguageAvailableResult.Available ||
					r == LanguageAvailableResult.CountryAvailable ||
					r == LanguageAvailableResult.CountryVarAvailable;
			}
			catch (Exception ex)
			{
				Debug.WriteLine("Error checking language; " + l + " " + ex);
			}
			return false;
		}

		sealed class SpeechProgressListener : UtteranceProgressListener
		{
			SpeechRequest request;

			public void SetRequest(SpeechRequest value) => Volatile.Write(ref request, value);

			public override void OnStart(string utteranceId) { }

			public override void OnDone(string utteranceId) =>
				Volatile.Read(ref request)?.OnChunkFinished(utteranceId, true);

			public override void OnStop(string utteranceId, bool interrupted) =>
				Volatile.Read(ref request)?.OnChunkFinished(utteranceId, false);

			[Obsolete("Use the overload that provides the error code.")]
			public override void OnError(string utteranceId) =>
				Volatile.Read(ref request)?.OnChunkFinished(utteranceId, false, "Unknown error");

			public override void OnError(string utteranceId, TextToSpeechError errorCode) =>
				Volatile.Read(ref request)?.OnChunkFinished(utteranceId, false, errorCode.ToString());
		}

		sealed class SpeechRequest(string[] chunkIds)
		{
			readonly HashSet<string> pending = new(chunkIds, StringComparer.Ordinal);

			public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

			public void OnChunkFinished(string chunkId, bool completed, string error = null)
			{
				lock (pending)
				{
					if (!pending.Remove(chunkId))
						return;

					if (error is not null)
						Completion.TrySetException(new InvalidOperationException($"Text-to-speech playback failed: {error}."));
					else if (!completed || pending.Count == 0)
						Completion.TrySetResult(completed);
				}
			}
		}

#pragma warning disable 0618
		void SetDefaultLanguage()
		{
			try
			{
				if (tts.DefaultLanguage == null && tts.Language != null)
					tts.SetLanguage(tts.Language);
				else if (tts.DefaultLanguage != null)
					tts.SetLanguage(tts.DefaultLanguage);
			}
			catch
			{
				if (tts.Language != null)
					tts.SetLanguage(tts.Language);
			}
		}
#pragma warning restore 0618
	}
}
