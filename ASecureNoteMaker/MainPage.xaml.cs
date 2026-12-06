using ASecureNoteMaker.Functions;
using ASecureNoteMaker.Models;
using CommunityToolkit.Maui.Storage;
using System.Security.Cryptography;

namespace ASecureNoteMaker;

public partial class MainPage : ContentPage
{
    private const string UntitledName = "Untitled Document";

    private readonly CurrentAppSettings _currentAppSettings = new();
    private IDispatcherTimer? _autoSaveTimer;
    private bool _isSaving;
    private bool _isDirty;
    private bool _settingsLoaded;
    private string _documentName = UntitledName;

    /// <summary>Used by the Windows close-button hook to ask about unsaved changes.</summary>
    internal static MainPage? Current { get; private set; }

    public MainPage()
    {
        InitializeComponent();
        Current = this;
        Loaded += OnPageLoaded;
        Note.TextChanged += (_, _) => SetDirty(true);
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (!_settingsLoaded)
            return;

        // Pick up changes made on the Settings page.
        _currentAppSettings.Settings = await SettingsStore.LoadAsync();
        RebuildHistoryMenu();
        ApplyAutoSaveSetting();
    }

    // ── Document state ───────────────────────────────────────────────────────

    private void SetDirty(bool dirty)
    {
        _isDirty = dirty;
        lblFileName.Text = dirty ? $"{_documentName} •" : _documentName;
        if (dirty)
            LastSavedTime.Text = "Unsaved changes";
    }

    private void SetDocument(string name, string text)
    {
        _documentName = name;
        Note.Text = text;
        SetDirty(false);
        LastSavedTime.Text = string.Empty;
    }

    private void ResetAppState()
    {
        _currentAppSettings.Clear();
        SetStatus("Ready to edit");
        SetDocument(UntitledName, string.Empty);
    }

    private void SetStatus(string message)
    {
        MainPageStatus.Text = message;
    }

    /// <summary>
    /// If there are unsaved changes, asks whether to save them. Returns true when it is OK to
    /// continue (nothing to save, saved successfully, or the user chose to discard).
    /// </summary>
    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!_isDirty)
            return true;

        const string save = "Save";
        const string discard = "Don't Save";
        string choice = await DisplayActionSheet($"Save changes to {_documentName}?", "Cancel", null, save, discard);

        return choice switch
        {
            save => await SaveTextAsync(),
            discard => true,
            _ => false,
        };
    }

    internal async Task<bool> ConfirmCloseAsync()
    {
        if (!await ConfirmDiscardChangesAsync())
            return false;

        _autoSaveTimer?.Stop();
        _currentAppSettings.Clear();
        return true;
    }

    // ── Auto-save ────────────────────────────────────────────────────────────

    private void ApplyAutoSaveSetting()
    {
        // Setting IsChecked raises CheckedChanged, which starts or stops the timer.
        if (AutoSaveCheckbox.IsChecked != _currentAppSettings.Settings.AutoSaveEnabled)
            AutoSaveCheckbox.IsChecked = _currentAppSettings.Settings.AutoSaveEnabled;
        else
            RestartAutoSaveTimer();
    }

    private void RestartAutoSaveTimer()
    {
        _autoSaveTimer?.Stop();
        if (!AutoSaveCheckbox.IsChecked)
            return;

        if (!double.TryParse(_currentAppSettings.Settings.AutoSaveTimeSeconds, out double intervalSeconds) || intervalSeconds <= 0)
            intervalSeconds = 30;

        if (_autoSaveTimer is null)
        {
            _autoSaveTimer = Dispatcher.CreateTimer();
            _autoSaveTimer.Tick += async (_, _) => await AutoSaveAsync();
        }
        _autoSaveTimer.Interval = TimeSpan.FromSeconds(intervalSeconds);
        _autoSaveTimer.Start();
    }

    private async Task AutoSaveAsync()
    {
        // Auto-save never interrupts with prompts: it only runs once the note has a file and a key.
        if (!_isDirty || _isSaving || _currentAppSettings.Key is null || string.IsNullOrWhiteSpace(_currentAppSettings.FileLocation))
            return;

        try
        {
            await SaveTextAsync();
        }
        catch (Exception ex)
        {
            SetStatus($"Auto-save failed: {ex.Message}");
        }
    }

    private void AutoSave_CheckedChanged(object sender, CheckedChangedEventArgs e)
    {
        RestartAutoSaveTimer();

        if (_settingsLoaded && _currentAppSettings.Settings.AutoSaveEnabled != e.Value)
        {
            _currentAppSettings.Settings.AutoSaveEnabled = e.Value;
            _ = SaveSettingsAsync();
        }
    }

    // ── Commands ─────────────────────────────────────────────────────────────

    private async void Exit_Clicked(object sender, EventArgs e)
    {
        if (await ConfirmCloseAsync())
            Application.Current?.Quit();
    }

    private async void NewFile_Clicked(object sender, EventArgs e)
    {
        if (!await ConfirmDiscardChangesAsync())
            return;

        ResetAppState();
    }

    private async void OnPageLoaded(object? sender, EventArgs e)
    {
        _currentAppSettings.Settings = await SettingsStore.LoadAsync();
        _settingsLoaded = true;
        RebuildHistoryMenu();
        ApplyAutoSaveSetting();

        string defaultFile = _currentAppSettings.Settings.DefaultFileLocation;
        if (string.IsNullOrWhiteSpace(defaultFile))
            return;

        if (!File.Exists(defaultFile))
        {
            SetStatus($"Default file not found: {Path.GetFileName(defaultFile)}");
            return;
        }

        await OpenAndDecryptFileAsync(defaultFile);
    }

    private async void OpenFile_Clicked(object sender, EventArgs e)
    {
        if (!await ConfirmDiscardChangesAsync())
            return;

        var result = await FilePicker.PickAsync();
        if (result is null)
            return;

        await OpenAndDecryptFileAsync(result.FullPath);
    }

    private async Task<string?> PromptForPassphraseAsync(string filename = "", bool isCreating = false, string? message = null,
        Func<string, Task<string?>>? verifyAsync = null)
    {
        var promptPage = new PassphrasePromptPage(filename, isCreating, message, verifyAsync);
        await Navigation.PushModalAsync(promptPage, animated: true);
        string? passphrase = await promptPage.Result;
        return string.IsNullOrEmpty(passphrase) ? null : passphrase;
    }

    private async Task OpenAndDecryptFileAsync(string filePath)
    {
        (string Text, NoteKey Key, bool WasLegacy)? opened = null;

        // Decrypt inside the prompt so a wrong passphrase can be retried without starting over.
        string? passphrase = await PromptForPassphraseAsync(filePath, verifyAsync: async attempt =>
        {
            try
            {
                opened = await Task.Run(() => FilEncryption.DecryptFile(filePath, attempt));
                return null;
            }
            catch (CryptographicException)
            {
                return "Wrong passphrase, or the file has been damaged or changed. Try again.";
            }
            catch (Exception ex)
            {
                return $"Could not open the file: {ex.Message}";
            }
        });

        if (passphrase is null || opened is not { } file)
        {
            opened?.Key.Dispose();
            return;
        }

        if (string.IsNullOrWhiteSpace(file.Text))
        {
            file.Key.Dispose();
            await DisplayAlert("Empty File", "The file appears to be empty.", "OK");
            return;
        }

        ResetAppState();
        SetDocument(Path.GetFileName(filePath), file.Text);
        _currentAppSettings.FullLocation = filePath;
        AddToRecentFiles(filePath);

        if (Passphrase.IsStrong(passphrase))
        {
            _currentAppSettings.SetKey(file.Key);
            SetStatus(file.WasLegacy
                ? "File opened (older format: it will be upgraded the next time you save)"
                : "File opened successfully");
        }
        else
        {
            // Don't keep re-encrypting with a weak passphrase; the next save asks for a new one.
            file.Key.Dispose();
            SetStatus("File opened. Auto-save is paused until you save with a stronger passphrase.");
            await DisplayAlert("Weak Passphrase",
                $"This file's passphrase is too easy to guess. When you next save, you will be asked to choose a new one (at least {FilEncryption.MinPassphraseLength} characters).",
                "OK");
        }
    }

    private async void SaveText_Clicked(object sender, EventArgs e)
    {
        await SaveTextAsync();
    }

    /// <summary>Saves the note, prompting for a passphrase and location if needed. Returns true if it was saved.</summary>
    private async Task<bool> SaveTextAsync()
    {
        if (_isSaving)
            return false;
        _isSaving = true;
        string previousSaveLabel = LastSavedTime.Text;

        try
        {
            if (_currentAppSettings.Key is null)
            {
                string? passphrase = await PromptForPassphraseAsync(isCreating: true);
                if (passphrase is null)
                    return false;

                SetStatus("Securing...");
                _currentAppSettings.SetKey(await Task.Run(() => NoteKey.Create(passphrase)));
            }

            string text = Note.Text ?? string.Empty;
            previousSaveLabel = LastSavedTime.Text;
            LastSavedTime.Text = "Saving...";
            using var encryptedStream = FilEncryption.EncryptToStream(text, _currentAppSettings.Key!);

            if (string.IsNullOrWhiteSpace(_currentAppSettings.FileLocation))
            {
                var fileSaverResult = await FileSaver.Default.SaveAsync(_currentAppSettings.FileName, encryptedStream);

                if (string.IsNullOrWhiteSpace(fileSaverResult.FilePath))
                {
                    SetStatus("Save cancelled");
                    LastSavedTime.Text = previousSaveLabel;
                    return false;
                }

                _currentAppSettings.FullLocation = fileSaverResult.FilePath;
            }
            else
            {
                string path = _currentAppSettings.FullLocation;
                await Task.Run(() => FilEncryption.WriteFileAtomically(path, encryptedStream));
            }

            _documentName = Path.GetFileName(_currentAppSettings.FullLocation);
            // The user may have kept typing while the file was being written.
            SetDirty(Note.Text != text);
            SetStatus($"Saved: {_documentName}");
            if (!_isDirty)
                LastSavedTime.Text = $"Saved {DateTime.Now:HH:mm:ss}";
            AddToRecentFiles(_currentAppSettings.FullLocation);
            return true;
        }
        catch (Exception ex)
        {
            LastSavedTime.Text = previousSaveLabel;
            await DisplayAlert("Save Failed", $"Could not save the file: {ex.Message}", "OK");
            return false;
        }
        finally
        {
            _isSaving = false;
        }
    }

    private void Settings_Clicked(object sender, EventArgs e)
    {
        Navigation.PushAsync(new SettingsPage());
    }

    // ── History ──────────────────────────────────────────────────────────────

    private void AddToRecentFiles(string filePath)
    {
        var recent = _currentAppSettings.Settings.RecentFiles;

        recent.Remove(filePath);
        recent.Insert(0, filePath);

        if (recent.Count > 5)
            recent.RemoveRange(5, recent.Count - 5);

        RebuildHistoryMenu();
        _ = SaveSettingsAsync();
    }

    private void RebuildHistoryMenu()
    {
        Historymnu.Clear();

        var recent = _currentAppSettings.Settings.RecentFiles;
        if (recent.Count == 0)
        {
            var empty = new MenuFlyoutItem { Text = "(No recent files)", IsEnabled = false };
            Historymnu.Add(empty);
            return;
        }

        foreach (string path in recent)
        {
            string path1 = path;
            var item = new MenuFlyoutItem { Text = Path.GetFileName(path1) };
            item.Clicked += async (_, _) => await OpenRecentFileAsync(path1);
            Historymnu.Add(item);
        }
    }

    private async Task OpenRecentFileAsync(string filePath)
    {
        if (!File.Exists(filePath))
        {
            await DisplayAlert("File Not Found", $"{Path.GetFileName(filePath)} could not be found. It may have been moved or deleted.", "OK");
            _currentAppSettings.Settings.RecentFiles.Remove(filePath);
            RebuildHistoryMenu();
            await SaveSettingsAsync();
            return;
        }

        if (!await ConfirmDiscardChangesAsync())
            return;

        await OpenAndDecryptFileAsync(filePath);
    }

    private async Task SaveSettingsAsync()
    {
        try
        {
            await SettingsStore.SaveAsync(_currentAppSettings.Settings);
        }
        catch
        {
            // Settings persistence failure is non-critical
        }
    }
}
