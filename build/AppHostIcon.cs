using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Build-only helper. Copy every native DIB and PNG unchanged so Explorer
// can choose the correct icon for each monitor's DPI.
public static class AtmosAppHostIcon
{
    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint BeginUpdateResourceW(string path, bool deleteExisting);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool UpdateResourceW(nint handle, nint type, nint id, ushort language, byte[] data, int size);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool EndUpdateResourceW(nint handle, bool discard);

    // Native apphosts need their own RT_VERSION for Explorer and Task Manager.
    // https://learn.microsoft.com/windows/win32/menurc/vs-versioninfo
    private static byte[] VersionResource(Version version)
    {
        using var data = new MemoryStream();
        using var writer = new BinaryWriter(data, Encoding.Unicode);
        void Align() { if ((data.Position & 3) != 0) writer.Write((ushort)0); }
        void Text(string text) => writer.Write(Encoding.Unicode.GetBytes(text + "\0"));
        void Block(string name, int length, bool text, Action content)
        {
            Align();
            long start = data.Position;
            writer.Write((ushort)0); // Reserve the byte count of this block.
            writer.Write(checked((ushort)length)); // UTF-16 units for text, bytes for binary values.
            writer.Write((ushort)(text ? 1 : 0));
            Text(name);
            Align();
            content();
            long end = data.Position;
            data.Position = start;
            writer.Write(checked((ushort)(end - start)));
            data.Position = end;
        }
        void Field(string key, string value) => Block(key, value.Length + 1, true, () => Text(value));

        Block("VS_VERSION_INFO", 52, false, () =>
        {
            // VS_FIXEDFILEINFO with matching file/product versions and VFT_APP.
            int high = (version.Major << 16) | version.Minor;
            int low = (version.Build << 16) | version.Revision;
            writer.Write(0xfeef04bdU);
            writer.Write(0x10000);
            writer.Write(high); writer.Write(low);
            writer.Write(high); writer.Write(low);
            writer.Write(0x3f); writer.Write(0);
            writer.Write(0x40004); writer.Write(1); writer.Write(0);
            writer.Write(0); writer.Write(0);
            Block("StringFileInfo", 0, true, () => Block("040904B0", 0, true, () =>
            {
                Field("CompanyName", "Atmos Temps");
                Field("FileDescription", "Atmos Temps");
                Field("FileVersion", version.ToString(4));
                Field("InternalName", "AtmosTemps.exe");
                Field("OriginalFilename", "AtmosTemps.exe");
                Field("ProductName", "Atmos Temps");
                Field("ProductVersion", version.ToString(4));
            }));
            // English (US), Unicode code page 1200.
            Block("VarFileInfo", 0, true, () => Block("Translation", 4, false, () => writer.Write(0x04b00409)));
        });
        return data.ToArray();
    }

    public static void Embed(string exe, string path, Version version)
    {
        const int Icon = 3, GroupIcon = 14, VersionInfo = 16;
        var ico = File.ReadAllBytes(path);
        if (ico.Length < 6 || BitConverter.ToUInt32(ico, 0) != 0x00010000)
            throw new InvalidDataException("Invalid ICO header.");
        int count = BitConverter.ToUInt16(ico, 4);
        if (count == 0 || 6 + count * 16 > ico.Length)
            throw new InvalidDataException("Invalid ICO directory.");

        // A group entry replaces the ICO file offset with a 16-bit resource ID.
        var group = new byte[6 + count * 14];
        Array.Copy(ico, group, 6);
        nint handle = BeginUpdateResourceW(exe, false);
        if (handle == 0) throw new Win32Exception();
        bool discard = true;
        try
        {
            for (int i = 0; i < count; i++)
            {
                int entry = 6 + i * 16, target = 6 + i * 14;
                int size = BitConverter.ToInt32(ico, entry + 8);
                int offset = BitConverter.ToInt32(ico, entry + 12);
                if (size <= 0 || offset < 6 + count * 16 || offset > ico.Length - size)
                    throw new InvalidDataException("Invalid ICO frame.");
                Array.Copy(ico, entry, group, target, 12);
                BitConverter.GetBytes((ushort)(i + 1)).CopyTo(group, target + 12);
                if (!UpdateResourceW(handle, Icon, i + 1, 0, ico.AsSpan(offset, size).ToArray(), size))
                    throw new Win32Exception();
            }
            if (!UpdateResourceW(handle, GroupIcon, 1, 0, group, group.Length))
                throw new Win32Exception();
            var metadata = VersionResource(version);
            if (!UpdateResourceW(handle, VersionInfo, 1, 0, metadata, metadata.Length))
                throw new Win32Exception();
            discard = false;
        }
        finally
        {
            if (!EndUpdateResourceW(handle, discard) && !discard) throw new Win32Exception();
        }
    }
}
