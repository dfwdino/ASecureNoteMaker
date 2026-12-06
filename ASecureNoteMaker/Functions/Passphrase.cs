namespace ASecureNoteMaker.Functions
{
    public static class Passphrase
    {
        /// <summary>Returns null when the passphrase is acceptable for encrypting a file, otherwise the reason it is not.</summary>
        public static string? Validate(string? passphrase)
        {
            if (string.IsNullOrWhiteSpace(passphrase))
                return "Please enter a passphrase.";

            if (passphrase.Length < FilEncryption.MinPassphraseLength)
                return $"Use at least {FilEncryption.MinPassphraseLength} characters. A few random words work well.";

            if (passphrase.Distinct().Count() < 5)
                return "That passphrase is too repetitive. Mix in more different characters or words.";

            return null;
        }

        public static bool IsStrong(string? passphrase) => Validate(passphrase) is null;
    }
}
