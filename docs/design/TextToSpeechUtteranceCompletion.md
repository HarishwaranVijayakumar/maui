# Text-to-speech utterance completion

This note covers part 2 of [dotnet/maui#14851](https://github.com/dotnet/maui/issues/14851): let a caller supply an ID and receive a notification when that speech request finishes. `SpeechOptions.Rate` already covers part 1. Speech-start events, word or sentence boundaries, and caller-supplied SSML are outside this proposal.

`SpeakAsync` is already awaitable, so a caller can associate its own ID with the returned task today. The proposed API makes that correlation explicit and reports **successful playback**, not merely the end of a task: some backends currently also complete the task normally when playback is stopped.

## Platform feasibility

**Yes for all four shipped MAUI platforms: Android, iOS, Mac Catalyst, and Windows.** The current backends already listen for native completion; no timer, polling, or word-boundary API is needed. The findings below are based on source and native API review, not device execution.

| Target | Completion signal | How to use it |
| --- | --- | --- |
| Android | [`UtteranceProgressListener.OnDone(utteranceId)`](https://developer.android.com/reference/android/speech/tts/UtteranceProgressListener#onDone(java.lang.String)) reports that playback of a native utterance has finished. The [current backend](../../src/Essentials/src/TextToSpeech/TextToSpeech.android.cs) uses the deprecated `IOnUtteranceCompletedListener`. | Replace the deprecated listener. MAUI splits long requests into multiple native utterances. Use unique internal IDs for each chunk, track them per request, and report success only after every chunk finishes. Do not expose the internal IDs or use the caller's ID as a native key. |
| iOS | [`AVSpeechSynthesizer.DidFinishSpeechUtterance`](https://developer.apple.com/documentation/avfaudio/avspeechsynthesizerdelegate/speechsynthesizer(_:didfinish:)) identifies the finished `AVSpeechUtterance`. | Reuse the [Apple backend's](../../src/Essentials/src/TextToSpeech/TextToSpeech.ios.tvos.watchos.cs) utterance identity check. Handle `DidCancelSpeechUtterance` and managed cancellation separately so a stopped request is not reported as finished. |
| Mac Catalyst | Uses the same `AVSpeechSynthesizer` backend as iOS, as configured in [Essentials.csproj](../../src/Essentials/src/Essentials.csproj). | Use the same implementation; verify it independently on Mac Catalyst. |
| Windows | [`MediaPlayer.MediaEnded`](https://learn.microsoft.com/en-us/uwp/api/windows.media.playback.mediaplayer.mediaended) means playback completed. The [current backend](../../src/Essentials/src/TextToSpeech/TextToSpeech.windows.cs) already subscribes to it. | Report success from `MediaEnded`, not when synthesis returns a stream or when `Play()` is called. Handle `MediaFailed`, synthesis exceptions, and cancellation separately, and always detach handlers and dispose playback resources. |

The [platform target list](../../Directory.Build.props) does not ship separate AppKit macOS, tvOS, watchOS, or Tizen targets for Essentials. The dormant AppKit backend has a `DidFinishSpeaking` callback with a success flag, but isn't compiled. The Apple source filename mentions tvOS and watchOS; that does not make them shipped targets. Tizen appears in the historical patch, not in the current TTS source. The non-platform .NET target uses a [fallback backend](../../src/Essentials/src/TextToSpeech/TextToSpeech.netstandard.cs) that throws and has no completion notification.

## Proposed implementation

1. Add an optional `UtteranceId` and a per-request `UtteranceCompleted` callback to [SpeechOptions](../../src/Essentials/src/TextToSpeech/TextToSpeech.shared.cs), for example `Action<string?>?`. Pass through the caller's ID unchanged (including `null` if omitted). Do not require IDs to be globally unique. A callback meets the request without a global subscription or new required members on `ITextToSpeech`, which would break existing custom implementations. Custom implementations can opt in to honoring the callback.
2. Capture the ID and callback when `SpeakAsync` is called, before it waits in the speech queue. Have each shipped backend return a distinct internal success outcome only on its native completion signal. Do not infer success from a normally completed task or `IsCancellationRequested` alone. Make the terminal transition atomic so that completion, cancellation, and failure cannot each claim the same request. Preserve the existing public cancellation behavior and surface playback errors rather than treating them as successful completion.
3. Keep the platform callbacks responsible only for settling the internal operation. Invoke the caller callback from the shared implementation after backend cleanup and after releasing the speech queue's semaphore. Invoke it once per successful `SpeakAsync` request, never for a cancelled, failed, or unsupported request. It is not guaranteed to run on the UI thread. If the callback throws, the caller observes that exception by awaiting `SpeakAsync`.
4. On Android, track pending chunk IDs per request and ignore callbacks for unknown, duplicate, or previous-request IDs. Account for concurrent native callbacks. Check the immediate `Speak` return value and handle `OnError` rather than waiting indefinitely for `OnDone`. Use the cancellation token to settle managed cancellation rather than depending on `OnStop`, which was added later than the listener itself.
5. Add XML documentation and update the applicable Essentials public API baselines on `main`, the branch for new APIs. Keep speech options and queue behavior otherwise unchanged.

## Use case: EPUB reader

When an EPUB reader submits a whole chapter in one `SpeakAsync` call, it can use the chapter ID to record that playback finished. This example uses the **proposed API**, not the current MAUI API:

```csharp
await TextToSpeech.SpeakAsync(chapterText, new SpeechOptions
{
    UtteranceId = "chapter-3",
    UtteranceCompleted = id =>
    {
        if (id is not null)
            MarkChapterAsRead(id);
    }
}, cancellationToken);

void MarkChapterAsRead(string chapterId)
{
    Console.WriteLine($"{chapterId} completed");
}
```

In the app, `MarkChapterAsRead` would save the reader's progress instead of just logging it. If the reader stops playback or playback fails, the callback does not run. If the app submits one paragraph per call, it should track paragraph completion and mark the chapter as read only after the final paragraph finishes.

### Try the prototype in Sandbox

Run the [Sandbox app](../../src/Controls/samples/Controls.Sample.Sandbox/Maui.Controls.Sample.Sandbox.csproj) against the in-tree MAUI libraries. Tap **Speak hello** on the **Speech completion** page. The status shows `Speaking...` during playback, then `Playback completed. ID: hello` using the ID received by the callback.

## What to verify before shipping

- On each shipped platform, a short request reports the supplied ID exactly once after playback. Queue two requests and check that each callback receives its own ID.
- On Android, a split request reports nothing after the first chunk and fires once after the last; a late or duplicate chunk callback cannot complete another request. Also test a rejected enqueue.
- Cancel both an active and a queued request. Neither should report success or interfere with the next request. Verify that a synthesis or playback failure does not report success.
- Verify that the callback can start another request without holding the original queue slot and that calls without a callback still behave as before.

## Historical patch

[The earlier `fix/ttsutterancetracking` comparison](https://github.com/dotnet/maui/compare/main...HarishwaranVijayakumar:fix/ttsutterancetracking?expand=1) is useful for identifying native hooks, not as a patch to apply as-is. On Android it reports completion for every chunk with the same caller ID, and reports start at the first chunk's completion. It also adds events directly to `ITextToSpeech`. The proposed design preserves the useful part of that work: reporting which caller request finished, once the entire request has played.
