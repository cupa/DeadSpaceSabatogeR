using System;
using System.Runtime.InteropServices;
using DeadSpace.DataSource;
using UnityEngine;

namespace DeadSpace.App
{
    /// <summary>
    /// Once the player has given their APK or IPA, the game window (title bar, taskbar, Alt+Tab) shows that release's
    /// own icon in place of the port's. The exe file keeps the port's icon: Windows reads that from the exe itself.
    /// Windows players only; the editor's window is left alone.
    /// </summary>
    public static class WindowIcon
    {
        /// <summary>The release's icon as a readable texture, or null if it has none that can be read.</summary>
        public static Texture2D Load(IGameFileSystem files)
        {
            var png = files is LayeredFileSystem layered ? layered.ReadAppIcon() : null;
            if (png == null) return null;
            if (CrushedPng.IsCrushed(png))
            {
                if (!CrushedPng.TryDecode(png, out var width, out var height, out var rgba)) return null;
                var crushed = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = "app icon" };
                // PNG rows run from the top; a texture's from the bottom.
                var flipped = new byte[rgba.Length];
                var stride = width * 4;
                for (var y = 0; y < height; y++) Buffer.BlockCopy(rgba, y * stride, flipped, (height - 1 - y) * stride, stride);
                crushed.LoadRawTextureData(flipped);
                crushed.Apply(false, false);
                return crushed;
            }
            var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { name = "app icon" };
            if (texture.LoadImage(png, markNonReadable: false)) return texture;
            UnityEngine.Object.Destroy(texture);
            return null;
        }

        /// <summary>Puts the release's icon on the game window, if there is one to show.</summary>
        public static void Apply(IGameFileSystem files)
        {
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            Texture2D icon = null;
            try
            {
                icon = Load(files);
                if (icon == null) return;
                var window = FindWindow("UnityWndClass", Application.productName);
                if (window == IntPtr.Zero) window = GetActiveWindow();
                if (window == IntPtr.Zero) return;
                var big = MakeIcon(icon, 256);
                var small = MakeIcon(icon, 32);
                if (big != IntPtr.Zero) SendMessage(window, WM_SETICON, (IntPtr)ICON_BIG, big);
                if (small != IntPtr.Zero) SendMessage(window, WM_SETICON, (IntPtr)ICON_SMALL, small);
                // Windows keeps the icons for the window's life; they are not destroyed here.
            }
            catch (Exception e)
            {
                UnityEngine.Debug.LogWarning($"[WindowIcon] The release's icon could not be shown: {e.Message}");
            }
            finally
            {
                if (icon != null) UnityEngine.Object.Destroy(icon);
            }
#endif
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private const uint WM_SETICON = 0x0080;
        private const int ICON_SMALL = 0, ICON_BIG = 1;

        /// <summary>An icon handle of <paramref name="size"/> pixels from the texture (smoothly scaled).</summary>
        private static IntPtr MakeIcon(Texture2D source, int size)
        {
            var header = new BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = size,
                biHeight = -size, // rows from the top
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0,
            };
            var colour = CreateDIBSection(IntPtr.Zero, ref header, 0, out var bits, IntPtr.Zero, 0);
            if (colour == IntPtr.Zero) return IntPtr.Zero;
            var pixels = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var c = (Color32)source.GetPixelBilinear((x + 0.5f) / size, 1f - (y + 0.5f) / size);
                var i = (y * size + x) * 4;
                pixels[i] = c.b;
                pixels[i + 1] = c.g;
                pixels[i + 2] = c.r;
                pixels[i + 3] = c.a;
            }
            Marshal.Copy(pixels, 0, bits, pixels.Length);
            var mask = CreateBitmap(size, size, 1, 1, IntPtr.Zero);
            var info = new ICONINFO { fIcon = true, hbmMask = mask, hbmColor = colour };
            var icon = CreateIconIndirect(ref info);
            DeleteObject(colour);
            DeleteObject(mask);
            return icon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth, biHeight;
            public ushort biPlanes, biBitCount;
            public uint biCompression, biSizeImage;
            public int biXPelsPerMeter, biYPelsPerMeter;
            public uint biClrUsed, biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct ICONINFO
        {
            [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
            public int xHotspot, yHotspot;
            public IntPtr hbmMask, hbmColor;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr FindWindow(string className, string windowName);
        [DllImport("user32.dll")] private static extern IntPtr GetActiveWindow();
        [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] private static extern IntPtr CreateIconIndirect(ref ICONINFO info);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER header, uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")] private static extern IntPtr CreateBitmap(int width, int height, uint planes, uint bitCount, IntPtr bits);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr handle);
#endif
    }
}
