using ASecureNoteMaker.Functions;

namespace ASecureNoteMaker;

public partial class PassphrasePromptPage : ContentPage
{
    private readonly TaskCompletionSource<string?> _tcs = new();
    private readonly bool _isCreating;
    private readonly Func<string, Task<string?>>? _verifyAsync;
    private bool _isBusy;

    public Task<string?> Result => _tcs.Task;

    /// <param name="isCreating">
    /// True when choosing the passphrase a file will be encrypted with: asks for it twice and
    /// requires a strong passphrase. False when unlocking an existing file.
    /// </param>
    /// <param name="verifyAsync">
    /// Optional check run before the prompt closes. Returns null to accept the passphrase, or an
    /// error message to show while keeping the prompt open so the user can try again.
    /// </param>
    public PassphrasePromptPage(string filename = "", bool isCreating = false, string? message = null,
        Func<string, Task<string?>>? verifyAsync = null)
    {
        InitializeComponent();
        _isCreating = isCreating;
        _verifyAsync = verifyAsync;

        ConfirmButton.Text = isCreating ? "Lock" : "Unlock";
        ConfirmBorder.IsVisible = isCreating;

        if (isCreating)
        {
            TitleLabel.Text = "Choose a Passphrase";
            PromptLabel.Text = $"Use at least {FilEncryption.MinPassphraseLength} characters. If you forget it, the note cannot be recovered.";
        }
        else if (!string.IsNullOrWhiteSpace(filename))
        {
            PromptLabel.Text = $"Enter the passphrase for:\n{Path.GetFileName(filename)}";
        }

        if (!string.IsNullOrWhiteSpace(message))
            PromptLabel.Text = $"{message}\n\n{PromptLabel.Text}";

        PassphraseEntry.Completed += async (_, _) =>
        {
            if (_isCreating)
                ConfirmEntry.Focus();
            else
                await TryCompleteAsync();
        };
        ConfirmEntry.Completed += async (_, _) => await TryCompleteAsync();
        Appearing += (_, _) => PassphraseEntry.Focus();
    }

    private void OnShowPassphraseChanged(object sender, CheckedChangedEventArgs e)
    {
        PassphraseEntry.IsPassword = !e.Value;
        ConfirmEntry.IsPassword = !e.Value;
    }

    private async void OnOkClicked(object sender, EventArgs e)
    {
        await TryCompleteAsync();
    }

    private async void OnCancelClicked(object sender, EventArgs e)
    {
        if (_isBusy) return;
        await CompleteAsync(null);
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorLabel.IsVisible = true;
    }

    private async Task TryCompleteAsync()
    {
        if (_isBusy) return;
        string passphrase = PassphraseEntry.Text ?? string.Empty;

        if (_isCreating)
        {
            string? problem = Passphrase.Validate(passphrase);
            if (problem is null && passphrase != ConfirmEntry.Text)
                problem = "The passphrases do not match.";

            if (problem is not null)
            {
                ShowError(problem);
                return;
            }
        }
        else if (string.IsNullOrEmpty(passphrase))
        {
            ShowError("Please enter the passphrase.");
            return;
        }

        if (_verifyAsync is not null)
        {
            string originalText = ConfirmButton.Text;
            _isBusy = true;
            ConfirmButton.IsEnabled = false;
            ConfirmButton.Text = "Unlocking...";
            ErrorLabel.IsVisible = false;

            string? error;
            try
            {
                error = await _verifyAsync(passphrase);
            }
            finally
            {
                _isBusy = false;
                ConfirmButton.IsEnabled = true;
                ConfirmButton.Text = originalText;
            }

            if (error is not null)
            {
                ShowError(error);
                PassphraseEntry.Text = string.Empty;
                PassphraseEntry.Focus();
                return;
            }
        }

        await CompleteAsync(passphrase);
    }

    private async Task CompleteAsync(string? passphrase)
    {
        if (_tcs.Task.IsCompleted) return;

        // Don't leave the passphrase sitting in the controls after the prompt closes.
        PassphraseEntry.Text = string.Empty;
        ConfirmEntry.Text = string.Empty;

        _tcs.SetResult(passphrase);
        await Navigation.PopModalAsync(animated: true);
    }
}
