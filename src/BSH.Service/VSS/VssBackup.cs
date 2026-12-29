using System.Diagnostics;
using Alphaleonis.Win32.Vss;

namespace BSH.Service.VSS
{
    public class VssBackup : IDisposable
    {
        IVssBackupComponents _backup = null!;
        Snapshot? _snap;

        public VssBackup()
        {
            InitializeBackup();
        }

        public void Setup(string volumeName)
        {
            Discovery(volumeName);
            PreBackup();
        }

        public void Dispose()
        {
            try
            {
                _backup.BackupComplete();
            }
            catch
            {
                // The backup may not have started. Release the snapshot in any case.
            }

            if (_snap != null)
            {
                _snap.Dispose();
                _snap = null;
            }

            _backup.Dispose();
        }

        void InitializeBackup()
        {
            var vss = VssFactoryProvider.Default.GetVssFactory();

            _backup = vss.CreateVssBackupComponents();

            // Passing null starts a new backup instead of resuming a saved one.
            _backup.InitializeForBackup(null);

            _backup.GatherWriterMetadata();
        }

        void Discovery(string fullPath)
        {
            _backup.FreeWriterMetadata();

            _snap = new Snapshot(_backup);
            var volumeRoot = Path.GetPathRoot(fullPath)
                ?? throw new ArgumentException($"Could not determine volume root for '{fullPath}'.", nameof(fullPath));
            _snap.AddVolume(volumeRoot);
        }

        void PreBackup()
        {
            _backup.SetBackupState(false,
                  true, VssBackupType.Full, false);

            _backup.PrepareForBackup();

            if (_snap == null)
            {
                throw new InvalidOperationException("VSS snapshot has not been created.");
            }

            _snap.Copy();
        }

        public string GetSnapshotPath(string localPath)
        {
            if (_snap == null)
            {
                throw new InvalidOperationException("VSS snapshot has not been set up. Call Setup() first.");
            }

            Trace.TraceInformation("New volume: " + _snap.Root);

            if (Path.GetPathRoot(localPath) is { Length: > 0 } root)
            {
                localPath = localPath[root.Length..];
            }
            string slash = Path.DirectorySeparatorChar.ToString();
            if (!_snap.Root.EndsWith(slash) && !localPath.StartsWith(slash))
            {
                localPath = localPath.Insert(0, slash);
            }

            localPath = localPath.Insert(0, _snap.Root);

            Trace.TraceInformation("Converted path: " + localPath);

            return localPath;
        }
    }
}
