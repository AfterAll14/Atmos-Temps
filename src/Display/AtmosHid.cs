using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace Atmos
{
    // Wire format: https://github.com/KastanEr/atmos-lcd/blob/main/PROTOCOL.md
    // One caller. Only transient real-time display commands and JPEG frames.
    internal sealed class AtmosHid : IDisposable
    {
        const int Report = 1024, Payload = 1000;
        const string Prefix = @"\\?\hid#vid_2516&pid_0222&mi_00#";
        readonly object lifetime = new object();
        SafeFileHandle port;
        volatile bool closed;
        byte session;

        AtmosHid() { }

        internal static AtmosHid Open()
        {
            var device = new AtmosHid();
            device.Run(device.Connect, "LCD handshake");
            return device;
        }

        static string FindDevice()
        {
            Guid hid;
            HidD_GetHidGuid(out hid);
            for (int attempt = 0; attempt < 3; attempt++)
            {
                int length;
                if (CM_Get_Device_Interface_List_SizeW(out length, ref hid, null, 0) != 0 || length < 1)
                    throw new IOException("Cannot measure the Windows HID interface list.");
                char[] list = new char[length];
                int result = CM_Get_Device_Interface_ListW(ref hid, null, list, length, 0);
                if (result == 0x1A) continue; // CR_BUFFER_SMALL after hotplug
                if (result != 0) throw new IOException("Cannot enumerate Windows HID interfaces.");
                string match = null;
                foreach (string path in new string(list).Split('\0'))
                {
                    if (!path.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    if (match != null) throw new IOException("Multiple Atmos LCDs found. Refusing to choose.");
                    match = path;
                }
                if (match == null) throw new IOException("No Atmos LCD (2516:0222 MI_00) found.");
                return match;
            }
            throw new IOException("The HID interface list kept changing.");
        }

        void Connect()
        {
            // Share reads only. Fail if another program has this display open for writing.
            string path = FindDevice();
            if (closed) return;
            var handle = CreateFileW(path, 0xC0000000, 1, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                handle.Dispose();
                if (error == 32) throw new IOException("The LCD is already in use. Close any other LCD controller.");
                throw new Win32Exception(error);
            }
            lock (lifetime)
            {
                if (closed) { handle.Dispose(); return; }
                port = handle;
            }
            var id = new Attributes { Size = Marshal.SizeOf(typeof(Attributes)) };
            IntPtr descriptor;
            if (HidD_GetAttributes(port, ref id) == 0 || id.Vendor != 0x2516 || id.Product != 0x0222 ||
                HidD_GetPreparsedData(port, out descriptor) == 0)
                throw new IOException("Cannot verify the Atmos LCD identity.");
            try
            {
                Caps caps;
                if (HidP_GetCaps(descriptor, out caps) != 0x110000)
                    throw new IOException("Cannot read the LCD HID capabilities.");
                if (caps.Page != 0xFFFF || caps.Input != Report || caps.Output != Report)
                    throw new IOException(string.Format("Unexpected HID page 0x{0:X4} or report lengths {1} in, {2} out.",
                        caps.Page, caps.Input, caps.Output));
            }
            finally { HidD_FreePreparsedData(descriptor); }

            // This report alone uses a two-byte control transfer on this panel.
            if (HidD_SetOutputReport(port, new byte[] { 2, 4 }, 2) == 0)
                throw new IOException("LCD handshake failed.", new Win32Exception(Marshal.GetLastWin32Error()));
        }

        // Bound the entire operation, including synchronous HID control transfers.
        // SafeFileHandle keeps an outstanding native call alive through cancellation.
        void Run(Action operation, string label)
        {
            if (closed) throw new ObjectDisposedException("AtmosHid");
            var task = Task.Factory.StartNew(operation, CancellationToken.None, TaskCreationOptions.None, TaskScheduler.Default);
            try
            {
                if (!task.Wait(2000))
                {
                    task.ContinueWith(t => t.Exception.Handle(e => true), TaskContinuationOptions.OnlyOnFaulted);
                    throw new TimeoutException(label + " timed out.");
                }
            }
            catch (AggregateException e) { Dispose(); throw new IOException(label + " failed. " + e.GetBaseException().Message, e.GetBaseException()); }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            lock (lifetime)
            {
                if (closed) return;
                closed = true;
                if (port == null) return;
                CancelIoEx(port, IntPtr.Zero);
                port.Dispose();
            }
        }

        static void Put16(byte[] b, int pos, int n)
        {
            b[pos] = (byte)(n >> 8);
            b[pos + 1] = (byte)(n & 255);
        }

        static byte[] Command(bool timestamp, long ms)
        {
            string body = timestamp ? "{\"timestamp\":" + ms.ToString(CultureInfo.InvariantCulture) + "}" : "{\"enable\":true}";
            string text = string.Format(CultureInfo.InvariantCulture,
                "{0} 1\r\nSeqNumber=42\r\nDate={1}\r\nContentType=json\r\nContentLength={2}\r\n\r\n{3}",
                timestamp ? "STATE timestamp" : "POST realtimeDisplay", ms / 1000, body.Length, body);
            byte[] b = new byte[Report];
            b[0] = 0x1E;
            b[1] = 0x5A;
            Put16(b, 2, text.Length + 5);
            int end = 4 + Encoding.ASCII.GetBytes(text, 0, text.Length, b, 4);
            int sum = 0;
            for (int i = 2; i < end; i++) sum += b[i];
            b[end] = (byte)(sum & 255);
            b[end + 1] = 0x5A;
            return b;
        }

        // Only padding may be absent from a short read. Never log arbitrary device text.
        static string ReplyProblem(byte[] b, int received)
        {
            if (received < 6 || received > b.Length) return "Invalid reply size " + received + ".";
            if (b[0] != 0x20 || b[1] != 0x5A)
                return string.Format("Unexpected reply prefix 0x{0:X2} 0x{1:X2}.", b[0], b[1]);
            int n = (b[2] << 8 | b[3]) - 5;
            if (n < 1 || n > received - 6)
                return string.Format("Reply declares {0} text bytes in a {1}-byte packet.", n, received);
            // Firmware can insert uncounted control bytes in the response body.
            var text = new StringBuilder(n);
            int i = 4, sum = b[2] + b[3], skipped = 0;
            while (i < received - 2 && text.Length < n)
            {
                char ch = (char)b[i++];
                if (ch < ' ' && ch != '\r' && ch != '\n') { skipped += ch; continue; }
                text.Append(ch);
                sum += ch;
            }
            if (text.Length != n || b[i + 1] != 0x5A) return "Truncated reply or missing end marker.";
            // Check the declared text or the on-wire bytes if a stray control was inserted.
            if (b[i] != (sum & 255) && b[i] != ((sum + skipped) & 255))
                return string.Format("Bad reply checksum 0x{0:X2}, expected 0x{1:X2} for {2} text bytes.", b[i], sum & 255, n);
            string reply = text.ToString();
            int split = reply.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            string header = split < 0 ? reply : reply.Substring(0, split);
            string[] lines = header.Split(new[] { "\r\n" }, StringSplitOptions.None);
            if (!lines[0].StartsWith("1 ", StringComparison.Ordinal)) return "Unknown reply version.";
            int status;
            if (!int.TryParse(lines[0].Substring(2), out status)) return "Invalid LCD status code.";
            if (status != 200) return "LCD returned status " + status + ".";
            bool ack = false;
            foreach (string line in lines)
            {
                int p = line.IndexOf('=');
                if (p < 0 || !line.Substring(0, p).Trim().Equals("AckNumber", StringComparison.OrdinalIgnoreCase)) continue;
                int sequence;
                if (ack || !int.TryParse(line.Substring(p + 1), out sequence)) return "Invalid AckNumber.";
                if (sequence != 43) return "Expected AckNumber 43, received " + sequence + ".";
                ack = true;
            }
            if (!ack) return "Missing AckNumber.";
            string body = split < 0 ? "" : reply.Substring(split + 4).Replace(" ", "");
            if (body.Contains("\"state\":") && !body.Contains("\"state\":\"success\"")) return "LCD rejected the request.";
            return null;
        }

        void Write(byte[] b)
        {
            int sent;
            if (!WriteFile(port, b, Report, out sent, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            if (sent != Report) throw new IOException("Short LCD write.");
        }

        void Exchange(bool timestamp)
        {
            long ms = (DateTime.UtcNow.Ticks - 621355968000000000L) / TimeSpan.TicksPerMillisecond;
            if (HidD_FlushQueue(port) == 0) throw new IOException("Cannot clear stale LCD replies.");
            Write(Command(timestamp, ms));
            var reply = new byte[Report];
            int received;
            if (!ReadFile(port, reply, Report, out received, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            string problem = ReplyProblem(reply, received);
            if (problem != null) throw new IOException(problem);
        }

        internal void KeepAlive()
        {
            Run(delegate { Exchange(true); }, "LCD timestamp");
            Run(delegate { Exchange(false); }, "LCD real-time mode");
        }

        static void Chunk(byte[] b, byte[] jpeg, int length, byte sessionId, int index)
        {
            int start = index * Payload, count = Math.Min(Payload, length - start);
            // The header's reserved bytes are always zero. Only the tail of a
            // partial final report needs clearing when the packet is reused.
            if (count < Payload) Array.Clear(b, 24 + count, Payload - count);
            b[0] = 0x1F;
            b[1] = 0x5C;
            Put16(b, 2, count + 20);
            b[4] = sessionId;
            Put16(b, 5, (length + Payload - 1) / Payload);
            Put16(b, 7, index);
            b[9] = 1; // Realtime only
            Buffer.BlockCopy(jpeg, start, b, 24, count);
        }

        readonly byte[] packet = new byte[Report];
        static int Frame(byte[] jpeg, int length, byte sessionId, byte[] b, Action<byte[]> write)
        {
            if (jpeg == null || length < 4 || length > jpeg.Length || length > ushort.MaxValue * Payload ||
                jpeg[0] != 255 || jpeg[1] != 216 || jpeg[length - 2] != 255 || jpeg[length - 1] != 217)
                throw new ArgumentException("A complete JPEG is required.");
            int count = (length + Payload - 1) / Payload;
            for (int index = 0; index < count; index++)
            {
                Chunk(b, jpeg, length, sessionId, index);
                if (write != null) write(b);
            }
            return count;
        }

        internal static int DryRun(byte[] jpeg)
        {
            return DryRun(jpeg, jpeg == null ? 0 : jpeg.Length);
        }

        internal static int DryRun(byte[] jpeg, int length)
        {
            return Frame(jpeg, length, 1, new byte[Report], null);
        }

        internal void SendFrame(byte[] jpeg)
        {
            SendFrame(jpeg, jpeg == null ? 0 : jpeg.Length);
        }

        internal void SendFrame(byte[] jpeg, int length)
        {
            Run(delegate
            {
                session = (byte)((session + 1) % 60);
                Frame(jpeg, length, session, packet, Write);
            }, "LCD frame");
        }

        static void TestReply(string text, int length, byte checksum, bool good)
        {
            byte[] b = new byte[Report];
            b[0] = 0x20; b[1] = 0x5A;
            Put16(b, 2, length);
            int end = 4 + Encoding.ASCII.GetBytes(text, 0, text.Length, b, 4);
            b[end] = checksum; b[end + 1] = 0x5A;
            if ((ReplyProblem(b, Report) == null) != good || (ReplyProblem(b, end + 2) == null) != good ||
                ReplyProblem(b, end + 1) == null)
                throw new InvalidDataException("LCD reply test failed for " + text);
        }

        internal static void SelfTest()
        {
            // The timestamp and checksum match the capture in atmos-lcd/src/device.rs.
            var t = Command(true, 1792810097605L);
            var r = Command(false, 1700000000123L);
            if (t[0] != 0x1E || t[1] != 0x5A || t[3] != 120 || t[119] != 12 || t[120] != 0x5A ||
                r[3] != 113 || r[112] != 164 || r[113] != 0x5A)
                throw new InvalidDataException("LCD command framing failed.");
            const string ok = "1 200\r\nAckNumber=43\r\n\r\n";
            TestReply(ok, 28, 96, true);
            TestReply(ok, 28, 97, false);
            TestReply("1 500\r\nAckNumber=43\r\n\r\n", 28, 99, false);
            TestReply("1 200\r\nAckNumber=1\r\n\r\n", 27, 41, false);
            TestReply("1 200\r\n\r\nAckNumber=43\r\n", 28, 96, false);
            TestReply(ok + "{\"state\":\"failed\"}", 46, 178, false);
            TestReply(ok + "{\"state\":\"success\"}", 47, 71, true);
            TestReply(ok + "{\"state\":\"\u0002success\"}", 47, 71, true);
            TestReply(ok + "{\"state\":\"\u0002success\"}", 47, 73, true);
            byte[] data = new byte[1001], b = new byte[Report];
            data[999] = 17; data[1000] = 23;
            Chunk(b, data, data.Length, 59, 0);
            if (b[0] != 31 || b[1] != 92 || b[2] != 3 || b[3] != 252 || b[4] != 59 ||
                b[6] != 2 || b[8] != 0 || b[9] != 1 || b[1023] != 17)
                throw new InvalidDataException("LCD chunk framing failed.");
            Chunk(b, data, data.Length, 59, 1);
            if (b[2] != 0 || b[3] != 21 || b[8] != 1 || b[9] != 1 || b[24] != 23 || b[1023] != 0)
                throw new InvalidDataException("LCD chunk padding failed.");
            byte[] scratch = new byte[200000];
            scratch[0]=scratch[1000]=255; scratch[1]=216; scratch[1001]=217;
            if(DryRun(scratch,1002)!=2)throw new InvalidDataException("LCD bounded frame failed.");
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Attributes { public int Size; public ushort Vendor, Product, Version; }
        [StructLayout(LayoutKind.Sequential, Size = 64)]
        struct Caps { public ushort Usage, Page, Input, Output; }

        [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_List_SizeW(out int count, ref Guid id, string filter, int flags);
        [DllImport("cfgmgr32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
        static extern int CM_Get_Device_Interface_ListW(ref Guid id, string filter, [Out] char[] data, int size, int flags);
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid id);
        [DllImport("hid.dll")] static extern byte HidD_GetAttributes(SafeFileHandle h, ref Attributes attributes);
        [DllImport("hid.dll")] static extern byte HidD_GetPreparsedData(SafeFileHandle h, out IntPtr data);
        [DllImport("hid.dll")] static extern byte HidD_FreePreparsedData(IntPtr data);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr data, out Caps caps);
        [DllImport("hid.dll")] static extern byte HidD_FlushQueue(SafeFileHandle h);
        [DllImport("hid.dll", SetLastError = true)] static extern byte HidD_SetOutputReport(SafeFileHandle h, byte[] b, int n);
        [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFileW(string p, uint access, int share, IntPtr sa, int mode, int flags, IntPtr template);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool ReadFile(SafeFileHandle h, [Out] byte[] b, int n, out int received, IntPtr ov);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int sent, IntPtr ov);
        [DllImport("kernel32.dll")] static extern bool CancelIoEx(SafeFileHandle h, IntPtr ov);
    }
}
