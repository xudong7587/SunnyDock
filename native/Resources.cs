// Build-time only. Keep the version used by theme-pack/Bundle.cs and the
// artwork used by Settings in sync with the Windows shell executable.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Resources {
    const int Icon = 3, GroupIcon = 14, VersionInfo = 16;
    const uint LoadAsDataFile = 2;
    static readonly int[] Sizes = {16, 20, 24, 32, 40, 48, 64, 96, 128, 256};

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr LoadLibraryEx(string path, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll")]
    static extern bool FreeLibrary(IntPtr module);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern uint SizeofResource(IntPtr module, IntPtr info);
    [DllImport("kernel32.dll", SetLastError=true)]
    static extern IntPtr LoadResource(IntPtr module, IntPtr info);
    [DllImport("kernel32.dll")]
    static extern IntPtr LockResource(IntPtr data);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr BeginUpdateResource(string path, bool deleteExisting);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool UpdateResource(IntPtr update, IntPtr type, IntPtr name,
                                      ushort language, byte[] data, uint length);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern bool EndUpdateResource(IntPtr update, bool discard);

    static IntPtr Check(IntPtr handle) {
        if (handle == IntPtr.Zero) throw new Win32Exception();
        return handle;
    }
    static byte[] Read(string path, int type, int id) {
        var module = Check(LoadLibraryEx(path, IntPtr.Zero, LoadAsDataFile));
        try {
            var info = Check(FindResource(module, (IntPtr)id, (IntPtr)type));
            var size = SizeofResource(module, info);
            if (size == 0) throw new Win32Exception();
            var address = Check(LockResource(Check(LoadResource(module, info))));
            var bytes = new byte[size];
            Marshal.Copy(address, bytes, 0, bytes.Length);
            return bytes;
        } finally { FreeLibrary(module); }
    }
    static void Put(IntPtr update, int type, int id, byte[] data) {
        if (!UpdateResource(update, (IntPtr)type, (IntPtr)id, 0, data, (uint)data.Length))
            throw new Win32Exception();
    }
    static byte[] Render(DrawingImage logo, int size) {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawImage(logo, new Rect(0, 0, size, size));
        var image = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using (var bytes = new MemoryStream()) {
            encoder.Save(bytes);
            return bytes.ToArray();
        }
    }
    static byte[] DirectoryBytes(byte[][] images) {
        // GRPICONDIR references RT_ICON resource IDs, unlike a file ICO's offsets.
        using (var stream = new MemoryStream())
        using (var writer = new BinaryWriter(stream)) {
            writer.Write((ushort)0);
            writer.Write((ushort)1);
            writer.Write((ushort)images.Length);
            for (int i = 0; i < images.Length; i++) {
                byte side = (byte)(Sizes[i] == 256 ? 0 : Sizes[i]);
                writer.Write(side);
                writer.Write(side);
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)32);
                writer.Write(images[i].Length);
                writer.Write((ushort)(i + 1));
            }
            return stream.ToArray();
        }
    }
    [STAThread]
    static int Main(string[] args) {
        try {
            string source = args[0], target = args[1];
            var version = Read(source, VersionInfo, 1);
            var settings = Assembly.LoadFrom(source).GetType("Settings", true);
            var logo = (DrawingImage)settings.GetField("Logo", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
            var images = Sizes.Select(size => Render(logo, size)).ToArray();
            var group = DirectoryBytes(images);
            var update = Check(BeginUpdateResource(target, false));
            try {
                Put(update, VersionInfo, 1, version);
                for (int i = 0; i < images.Length; i++) Put(update, Icon, i + 1, images[i]);
                Put(update, GroupIcon, 1, group);
            } catch {
                EndUpdateResource(update, true);
                throw;
            }
            if (!EndUpdateResource(update, false)) throw new Win32Exception();
            var info = FileVersionInfo.GetVersionInfo(target);
            if (info.CompanyName != "xudong7587" || info.OriginalFilename != "SunnyDock.exe" ||
                info.FileVersion != FileVersionInfo.GetVersionInfo(source).FileVersion ||
                new Version(info.FileVersion) < new Version(1, 1, 22))
                throw new InvalidDataException("Native executable is incompatible with SunnyDock theme packs.");
            if (!Read(target, GroupIcon, 1).SequenceEqual(group))
                throw new InvalidDataException("Icon directory verification failed.");
            for (int i = 0; i < images.Length; i++)
                if (!Read(target, Icon, i + 1).SequenceEqual(images[i]))
                    throw new InvalidDataException("Icon verification failed at " + Sizes[i] + " px.");
            return 0;
        } catch (Exception e) {
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}
