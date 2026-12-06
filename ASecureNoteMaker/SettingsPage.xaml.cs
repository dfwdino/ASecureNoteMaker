using ASecureNoteMaker.Extensions;
using ASecureNoteMaker.Models;
using System.Linq;

namespace ASecureNoteMaker;

public partial class SettingsPage : ContentPage
{
    SettingsModel _SettingsModel = new SettingsModel();
    public SettingsPage()
	{
		InitializeComponent();
	}

    private async Task LoadSettingsAsync()
    {
        _SettingsModel = await SettingsStore.LoadAsync();

        DefaultFileLocationEntry.Text = _SettingsModel.DefaultFileLocation;
        AutoSaveTimer.Text = _SettingsModel.AutoSaveTimeSeconds;
    }

    private async void OnSaveButtonClicked(object sender, EventArgs e)
    {
        string timerText = AutoSaveTimer.Text?.Trim() ?? string.Empty;

        if (!string.IsNullOrWhiteSpace(timerText))
        {
            if (!double.TryParse(timerText, out double seconds) || seconds <= 0)
            {
                await DisplayAlert("Invalid Value", "Auto-save interval must be a positive number of seconds.", "OK");
                return;
            }
        }

        _SettingsModel.DefaultFileLocation = DefaultFileLocationEntry.Text?.Trim() ?? string.Empty;
        _SettingsModel.AutoSaveTimeSeconds = string.IsNullOrWhiteSpace(timerText) ? "30" : timerText;

        try
        {
            await SettingsStore.SaveAsync(_SettingsModel);
        }
        catch (Exception ex)
        {
            await DisplayAlert("Save Failed", $"Could not save settings: {ex.Message}", "OK");
            return;
        }

        await DisplayAlert("Saved", "Settings have been saved.", "OK");
    }

    private async void OnBrowseButtonClicked(object sender, EventArgs e)
    {
        var result = await FilePicker.PickAsync();

        if (result is null)
            return;

        _SettingsModel.DefaultFileLocation = result.FullPath;
        DefaultFileLocationEntry.Text = _SettingsModel.DefaultFileLocation;
    }

    private void OnAutoSaveTimerTextChanged(object sender, TextChangedEventArgs e)
    {
        string filtered = new string(e.NewTextValue.Where(char.IsDigit).ToArray());
        if (filtered != e.NewTextValue)
            AutoSaveTimer.Text = filtered;
    }

    private async void ContentPage_Loaded(object sender, EventArgs e)
    {
        await LoadSettingsAsync();
    }
}