using Alphaleonis.Win32.Vss;

namespace BSH.Service.VSS
{
    class Snapshot : IDisposable
    {
        readonly IVssBackupComponents _backup;
        VssSnapshotProperties? _props;
        Guid _set_id;
        Guid _snap_id;

        public Snapshot(IVssBackupComponents backup)
        {
            _backup = backup;
            _set_id = backup.StartSnapshotSet();
        }

        public void Dispose()
        {
            try
            {
                Delete();
            }
            catch
            {
                // Windows may have removed the snapshot already.
            }
        }

        public void AddVolume(string volumeName)
        {
            if (_backup.IsVolumeSupported(volumeName))
            {
                _snap_id = _backup.AddToSnapshotSet(volumeName);
            }
            else
            {
                throw new VssVolumeNotSupportedException(volumeName);
            }
        }

        public void Copy()
        {
            _backup.DoSnapshotSet();
        }

        public void Delete()
        {
            _backup.DeleteSnapshotSet(_set_id, false);
        }

        public string Root
        {
            get
            {
                if (_props == null)
                {
                    _props = _backup.GetSnapshotProperties(_snap_id);
                }

                return _props.SnapshotDeviceObject;
            }
        }
    }
}
