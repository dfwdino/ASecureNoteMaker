namespace ASecureNoteMaker.Models
{
    internal class CurrentAppSettings : IDisposable
    {
        private const string DefaultFileNamePrefix = "TodaysFile";
        private string _fileName = string.Empty;

        /// <summary>
        /// The derived encryption key for the open note. The passphrase itself is not kept;
        /// this key is zeroed when the note is closed.
        /// </summary>
        public NoteKey? Key { get; private set; }
        public string FileLocation { get; set; } = string.Empty;
        public SettingsModel Settings { get; set; } = new();

        public string FileName
        {
            get => string.IsNullOrWhiteSpace(_fileName) ? GenerateDefaultFileName() : _fileName;
            set => _fileName = string.IsNullOrWhiteSpace(value) ? GenerateDefaultFileName() : value;
        }

        public string FullLocation
        {
            get => string.IsNullOrEmpty(FileLocation) ? string.Empty : Path.Combine(FileLocation, FileName);
            set
            {
                if (string.IsNullOrEmpty(value))
                {
                    FileLocation = string.Empty;
                    FileName = string.Empty;
                }
                else
                {
                    FileLocation = Path.GetDirectoryName(value) ?? string.Empty;
                    FileName = Path.GetFileName(value);
                }
            }
        }

        private static string GenerateDefaultFileName() => $"{DefaultFileNamePrefix}-{DateTime.Now.ToFileTime()}{FilEncryption.FileExtension}";

        public void SetKey(NoteKey? key)
        {
            if (!ReferenceEquals(Key, key))
                Key?.Dispose();
            Key = key;
        }

        public void Clear()
        {
            SetKey(null);
            _fileName = string.Empty;
            FileLocation = string.Empty;
        }

        public void Dispose()
        {
            Clear();
            GC.SuppressFinalize(this);
        }
    }
}
