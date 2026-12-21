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

        /// <remarks>
        /// Kept out of the constructor so that Dispose() still runs if this throws.
        /// </remarks>
        public void Setup(string volumeName)
        {
            Discovery(volumeName);
            PreBackup();
        }

        /// <summary>
        /// Notifies the writers, deletes the shadow copy and releases the backup components.
        /// Must be called when this class is no longer used.
        /// </summary>
        public void Dispose()
        {
            // A failed completion notice must not prevent the snapshot from being deleted.
            try { _backup.BackupComplete(); } catch { }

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

            // Each backup needs its own components object; it cannot be reused.
            _backup = vss.CreateVssBackupComponents();

            // Passing null starts a new backup instead of resuming a saved one.
            _backup.InitializeForBackup(null);

            _backup.GatherWriterMetadata();
        }

        void Discovery(string fullPath)
        {
            // The writer metadata is no longer needed once it has been gathered.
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

            // Blocks until the writers have finished their background preparations.
            _backup.PrepareForBackup();

            if (_snap == null)
            {
                throw new InvalidOperationException("VSS snapshot has not been created.");
            }

            // Writers freeze I/O to the selected volumes for up to 10 seconds during the snapshot.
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
