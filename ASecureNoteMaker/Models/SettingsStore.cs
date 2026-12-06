using System.Text.Json;

namespace ASecureNoteMaker.Models
{
    /// <summary>
    /// Loads and saves settings through the platform's SecureStorage (DPAPI / Keystore / Keychain)
    /// so recent file names and locations are not left in a plain-text file.
    /// </summary>
    internal static class SettingsStore
    {
        private const string StorageKey = "settings";
        private static readonly string LegacyFilePath = Path.Combine(FileSystem.AppDataDirectory, "Settings.json");

        public static async Task<SettingsModel> LoadAsync()
        {
            try
            {
                string? json = await SecureStorage.Default.GetAsync(StorageKey);
                if (json is not null)
                    return Deserialize(json);

                // One-time migration from the old plain-text settings file.
                if (File.Exists(LegacyFilePath))
                {
                    var migrated = Deserialize(await File.ReadAllTextAsync(LegacyFilePath));
                    await SaveAsync(migrated);
                    File.Delete(LegacyFilePath);
                    return migrated;
                }
            }
            catch
            {
                // Unreadable settings are not fatal; start from defaults.
            }

            return new SettingsModel();
        }

        public static async Task SaveAsync(SettingsModel settings)
        {
            await SecureStorage.Default.SetAsync(StorageKey, JsonSerializer.Serialize(settings));
        }

        private static SettingsModel Deserialize(string json) =>
            JsonSerializer.Deserialize<SettingsModel>(json) ?? new SettingsModel();
    }
}
