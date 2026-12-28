using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace C4F.DevKit.PreviewHandler.PreviewHandlerHost
{
    /// <summary>
    /// Exposes the read-only preview stream as a COM IStream.
    /// <remarks>Does not support advanced operations like the Revert() operation, options specified in Commit(), basic stat values, etc.</remarks>
    /// </summary>
    internal sealed class StreamWrapper : IStream
    {
        private const int STG_E_INVALIDFUNCTION = 32774;
        private const int CHUNK = 4096;

        private const string METHOD_NOT_SUPPORTED = "Method not supported.";
        private const string UNKNOWN_ERROR = "Unknown error.";

        private readonly Stream _stream;

        internal StreamWrapper(Stream stream)
        {
            _stream = stream;
        }

        public void Clone(out IStream ppstm)
        {
            ppstm = null;
            throw new ExternalException(METHOD_NOT_SUPPORTED, STG_E_INVALIDFUNCTION);
        }

        public void Commit(int grfCommitFlags)
        {
            _stream.Flush();
        }

        public void CopyTo(IStream pstm, long cb, IntPtr pcbRead, IntPtr pcbWritten)
        {
            byte[] buffer = new byte[CHUNK];
            long written = 0;
            int read = 0;

            if (cb != 0)
            {
                do
                {
                    int count = CHUNK;
                    if (written + CHUNK > cb)
                    {
                        count = (int)(cb - written);
                    }

                    if ((read = _stream.Read(buffer, 0, count)) == 0)
                    {
                        break;
                    }

                    pstm.Write(buffer, read, IntPtr.Zero);
                    written += read;

                } while (written < cb);
            }

            if (pcbRead != IntPtr.Zero)
            {
                Marshal.WriteInt64(pcbRead, written);
            }

            if (pcbWritten != IntPtr.Zero)
            {
                Marshal.WriteInt64(pcbWritten, written);
            }
        }

        public void LockRegion(long libOffset, long cb, int dwLockType)
        {
            throw new ExternalException(METHOD_NOT_SUPPORTED, STG_E_INVALIDFUNCTION);
        }

        public void Read(byte[] pv, int cb, IntPtr pcbRead)
        {
            int read = 0;
            if (cb != 0)
            {
                read = _stream.Read(pv, 0, cb);
            }

            if (pcbRead != IntPtr.Zero)
            {
                Marshal.WriteInt32(pcbRead, read);
            }
        }

        public void Revert()
        {
            throw new ExternalException(METHOD_NOT_SUPPORTED, STG_E_INVALIDFUNCTION);
        }

        public void Seek(long dlibMove, int dwOrigin, IntPtr plibNewPosition)
        {
            long newPosition;

            try
            {
                newPosition = _stream.Seek(dlibMove, (SeekOrigin)dwOrigin);
            }
            catch (ArgumentException)
            {
                throw new ExternalException(UNKNOWN_ERROR, STG_E_INVALIDFUNCTION);
            }

            if (plibNewPosition != IntPtr.Zero)
            {
                Marshal.WriteInt64(plibNewPosition, newPosition);
            }
        }

        public void SetSize(long libNewSize)
        {
            _stream.SetLength(libNewSize);
        }

        public void Stat(out System.Runtime.InteropServices.ComTypes.STATSTG pstatstg, int grfStatFlag)
        {
            pstatstg = new System.Runtime.InteropServices.ComTypes.STATSTG();
            pstatstg.cbSize = _stream.Length;
        }

        public void UnlockRegion(long libOffset, long cb, int dwLockType)
        {
            throw new ExternalException(METHOD_NOT_SUPPORTED, STG_E_INVALIDFUNCTION);
        }

        public void Write(byte[] pv, int cb, IntPtr pcbWritten)
        {
            if (cb != 0)
            {
                _stream.Write(pv, 0, cb);
            }

            if (pcbWritten != IntPtr.Zero)
            {
                Marshal.WriteInt32(pcbWritten, cb);
            }
        }
    }
}
