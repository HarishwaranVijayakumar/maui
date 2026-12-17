using Microsoft.Maui.Media;

namespace Maui.Controls.Sample;

public partial class MainPage : ContentPage
{
	public MainPage()
	{
		InitializeComponent();
	}

	async void OnSpeakHelloClicked(object? sender, EventArgs e)
	{
		SpeakHelloButton.IsEnabled = false;
		StatusLabel.Text = "Speaking...";
		var result = "Speech ended without a completion callback.";

		try
		{
			await TextToSpeech.SpeakAsync("Hello! This is a text-to-speech completion sample.", new SpeechOptions
			{
				UtteranceId = "hello",
				UtteranceCompleted = id => result = $"Playback completed. ID: {id}"
			});
			StatusLabel.Text = result;
		}
		catch (Exception ex)
		{
			StatusLabel.Text = $"Speech failed: {ex.Message}";
		}
		finally
		{
			SpeakHelloButton.IsEnabled = true;
		}
	}
}