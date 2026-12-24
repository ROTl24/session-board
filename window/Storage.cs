using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace SessionBoard
{
    /// <summary>
    /// 只读地查别的工具的 SQLite 库，用系统自带的 winsqlite3.dll。
    /// 那些工具随时在写：每次用时打开、查完就关，不一直占着它们的文件。出错时抛 IOException。
    /// </summary>
    sealed class Sqlite : IDisposable
    {
        const string Dll = "winsqlite3.dll";
        const int HasRow = 100, Done = 101;
        const int OpenReadOnly = 0x1, OpenUri = 0x40;
        const int TypeInteger = 1, TypeFloat = 2, TypeText = 3;
        /// <summary>让 SQLite 自己复制一份传进去的文字。</summary>
        static readonly IntPtr Transient = new IntPtr(-1);

        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_close_v2(IntPtr db);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_busy_timeout(IntPtr db, int ms);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr statement, IntPtr tail);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_bind_int64(IntPtr statement, int index, long value);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_bind_text(IntPtr statement, int index, byte[] text, int length, IntPtr destructor);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_step(IntPtr statement);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_finalize(IntPtr statement);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_column_count(IntPtr statement);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern IntPtr sqlite3_column_name(IntPtr statement, int column);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_column_type(IntPtr statement, int column);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern long sqlite3_column_int64(IntPtr statement, int column);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern double sqlite3_column_double(IntPtr statement, int column);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern IntPtr sqlite3_column_text(IntPtr statement, int column);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern int sqlite3_column_bytes(IntPtr statement, int column);
        [DllImport(Dll, CallingConvention = CallingConvention.StdCall)]
        static extern IntPtr sqlite3_errmsg(IntPtr db);

        readonly string name;
        IntPtr db;

        public Sqlite(string path)
        {
            name = Path.GetFileName(path);
            // 没有 -wal 文件说明没有程序开着这个库：声明它不会变再读，不然 SQLite 会在旁边留下两个空的辅助文件。
            string mode = File.Exists(path + "-wal") ? "mode=ro" : "immutable=1";
            string uri = "file:///" + path.Replace('\\', '/').Replace("%", "%25").Replace("?", "%3f").Replace("#", "%23") + "?" + mode;
            int result = sqlite3_open_v2(Utf8(uri), out db, OpenReadOnly | OpenUri, IntPtr.Zero);
            if (result != 0)
            {
                string why = Error(result);
                Dispose();
                throw new IOException(why);
            }
            sqlite3_busy_timeout(db, 500);
        }

        public void Dispose()
        {
            sqlite3_close_v2(db);
            db = IntPtr.Zero;
        }

        /// <summary>
        /// 一行是列名到值的字典：整数是 long，小数是 double，文字是 string，其余是 null。args 依次填 SQL 里的问号，只有 string 和 long 两种。
        /// 边取边给，没取完就停下也会释放语句。
        /// </summary>
        public IEnumerable<IDictionary<string, object>> Query(string sql, params object[] args)
        {
            IntPtr statement;
            Check(sqlite3_prepare_v2(db, Utf8(sql), -1, out statement, IntPtr.Zero));
            try
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string text = args[i] as string;
                    byte[] bytes = text == null ? null : Encoding.UTF8.GetBytes(text);
                    Check(bytes == null ? sqlite3_bind_int64(statement, i + 1, (long)args[i]) : sqlite3_bind_text(statement, i + 1, bytes, bytes.Length, Transient));
                }
                string[] columns = new string[sqlite3_column_count(statement)];
                for (int i = 0; i < columns.Length; i++) columns[i] = Marshal.PtrToStringAnsi(sqlite3_column_name(statement, i));
                while (true)
                {
                    int result = sqlite3_step(statement);
                    if (result == Done) yield break;
                    if (result != HasRow) throw new IOException(Error(result));
                    Dictionary<string, object> row = new Dictionary<string, object>(columns.Length);
                    for (int i = 0; i < columns.Length; i++) row[columns[i]] = Value(statement, i);
                    yield return row;
                }
            }
            finally
            {
                sqlite3_finalize(statement);
            }
        }

        static object Value(IntPtr statement, int column)
        {
            switch (sqlite3_column_type(statement, column))
            {
                case TypeInteger: return sqlite3_column_int64(statement, column);
                case TypeFloat: return sqlite3_column_double(statement, column);
                case TypeText:
                    IntPtr text = sqlite3_column_text(statement, column);
                    byte[] bytes = new byte[sqlite3_column_bytes(statement, column)];
                    Marshal.Copy(text, bytes, 0, bytes.Length);
                    return Encoding.UTF8.GetString(bytes);
                default: return null;
            }
        }

        void Check(int result)
        {
            if (result != 0) throw new IOException(Error(result));
        }

        string Error(int result)
        {
            return name + "：" + Marshal.PtrToStringAnsi(sqlite3_errmsg(db)) + "（" + result + "）";
        }

        static byte[] Utf8(string text)
        {
            return Encoding.UTF8.GetBytes(text + "\0");
        }
    }

    /// <summary>边读边解开 .zst 文件，用系统自带的 archiveint.dll（系统的 tar 命令也用它）。</summary>
    sealed class ZstdStream : Stream
    {
        const string Dll = "archiveint.dll";

        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr archive_read_new();
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int archive_read_free(IntPtr archive);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int archive_read_support_filter_zstd(IntPtr archive);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int archive_read_support_format_raw(IntPtr archive);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
        static extern int archive_read_open_filename_w(IntPtr archive, string file, IntPtr block);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern int archive_read_next_header(IntPtr archive, out IntPtr entry);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
        static extern IntPtr archive_read_data(IntPtr archive, byte[] buffer, IntPtr size);

        IntPtr archive;

        /// <summary>这台电脑的系统能不能解 zstd。老系统没有这个 DLL，或者它不认这种压缩。</summary>
        public static readonly bool Supported = Probe();

        static bool Probe()
        {
            if (!File.Exists(Path.Combine(Environment.SystemDirectory, Dll))) return false;
            IntPtr a = archive_read_new();
            // 自己解不了、要靠另装的 zstd 程序时返回的不是 0。
            bool supported = archive_read_support_filter_zstd(a) == 0;
            archive_read_free(a);
            return supported;
        }

        public ZstdStream(string path)
        {
            archive = archive_read_new();
            archive_read_support_filter_zstd(archive);
            archive_read_support_format_raw(archive);
            IntPtr entry;
            if (archive_read_open_filename_w(archive, path, new IntPtr(1 << 18)) == 0 && archive_read_next_header(archive, out entry) == 0) return;
            Dispose();
            throw new IOException("解不开 " + Path.GetFileName(path));
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            byte[] into = offset == 0 ? buffer : new byte[count];
            long n = archive_read_data(archive, into, new IntPtr(count)).ToInt64();
            if (n < 0) throw new IOException("压缩文件不完整");
            if (offset > 0) Buffer.BlockCopy(into, 0, buffer, offset, (int)n);
            return (int)n;
        }

        protected override void Dispose(bool disposing)
        {
            if (archive != IntPtr.Zero) archive_read_free(archive);
            archive = IntPtr.Zero;
            base.Dispose(disposing);
        }

        public override bool CanRead { get { return true; } }
        public override bool CanSeek { get { return false; } }
        public override bool CanWrite { get { return false; } }
        public override long Length { get { throw new NotSupportedException(); } }
        public override long Position { get { throw new NotSupportedException(); } set { throw new NotSupportedException(); } }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) { throw new NotSupportedException(); }
        public override void SetLength(long value) { throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) { throw new NotSupportedException(); }
    }
}
