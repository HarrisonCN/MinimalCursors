using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MinimalCursorTrail
{
    public enum TrailStyle
    {
        Bubble = 0,   // Jepri Concept 3 signature double-bordered bubbles
        Ribbon = 1,   // Smooth tapered fluid ribbon
        Sparkle = 2   // Floating pastel star-dust particles
    }

    public class TrailTheme
    {
        public string Id;
        public string Name;
        public Color Fill1;
        public Color Fill2;
        public Color Stroke;
        public Color Halo;

        public TrailTheme(string id, string name, Color f1, Color f2, Color stroke, Color halo)
        {
            Id = id;
            Name = name;
            Fill1 = f1;
            Fill2 = f2;
            Stroke = stroke;
            Halo = halo;
        }
    }

    public struct TrailNode
    {
        public float X;
        public float Y;
        public float Age;      // 0.0 (newest) -> 1.0 (expired)
        public float DriftX;
        public float DriftY;
    }

    // =========================================================================
    // Native Win32 Interop
    // =========================================================================
    internal static class NativeWin32
    {
        public const int WS_EX_LAYERED = 0x00080000;
        public const int WS_EX_TRANSPARENT = 0x00000020;
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int ULW_ALPHA = 0x00000002;
        public const byte AC_SRC_OVER = 0x00;
        public const byte AC_SRC_ALPHA = 0x01;

        public const int WM_CLOSE = 0x0010;
        public const int WM_HOTKEY = 0x0312;
        public const int WM_APP_TOGGLE_TRAIL = 0x8001;
        public const int WM_APP_TOGGLE_GUARD = 0x8002;

        public const uint MOD_ALT = 0x0001;
        public const uint SPI_SETCURSORS = 0x0057;
        public const uint SPI_SETMOUSETRAILS = 0x005D;
        public const uint SPI_GETMOUSETRAILS = 0x005E;

        public const uint IMAGE_CURSOR = 2;
        public const uint LR_LOADFROMFILE = 0x00000010;
        public const uint LR_DEFAULTSIZE = 0x00000040;
        public const uint OCR_PERSON = 32672;

        public const uint CURSOR_SHOWING = 0x00000001;
        public const int WH_MOUSE_LL = 14;
        public const int WM_MOUSEMOVE = 0x0200;

        public const uint EVENT_OBJECT_NAMECHANGE = 0x800C;
        public const uint EVENT_OBJECT_SHOW = 0x8002;
        public const uint EVENT_OBJECT_HIDE = 0x8003;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;
        public const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
        public const int OBJID_CURSOR = -9;

        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const uint SWP_HIDEWINDOW = 0x0080;
        public const uint SWP_NOOWNERZORDER = 0x0200;

        public const uint MONITOR_DEFAULTTONEAREST = 2;
        public const int MDT_EFFECTIVE_DPI = 0;

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
        public const uint TOKEN_QUERY = 0x0008;
        public const int TokenElevation = 20;

        public static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new IntPtr(-4);

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT { public int x; public int y; }

        [StructLayout(LayoutKind.Sequential)]
        public struct SIZE { public int cx; public int cy; }

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        public struct BLENDFUNCTION
        {
            public byte BlendOp;
            public byte BlendFlags;
            public byte SourceConstantAlpha;
            public byte AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct CURSORINFO
        {
            public int cbSize;
            public uint flags;
            public IntPtr hCursor;
            public POINT ptScreenPos;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct ICONINFO
        {
            [MarshalAs(UnmanagedType.Bool)]
            public bool fIcon;
            public int xHotspot;
            public int yHotspot;
            public IntPtr hbmMask;
            public IntPtr hbmColor;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAP
        {
            public int bmType;
            public int bmWidth;
            public int bmHeight;
            public int bmWidthBytes;
            public ushort bmPlanes;
            public ushort bmBitsPixel;
            public IntPtr bmBits;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFOHEADER
        {
            public uint biSize;
            public int biWidth;
            public int biHeight;
            public ushort biPlanes;
            public ushort biBitCount;
            public uint biCompression;
            public uint biSizeImage;
            public int biXPelsPerMeter;
            public int biYPelsPerMeter;
            public uint biClrUsed;
            public uint biClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct TOKEN_ELEVATION
        {
            public uint TokenIsElevated;
        }

        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate void WinEventDelegate(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool UpdateLayeredWindow(
            IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
            IntPtr hdcSrc, ref POINT pptSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr GetDC(IntPtr hWnd);

        [DllImport("user32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr CreateCompatibleDC(IntPtr hDC);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool DeleteDC(IntPtr hdc);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);

        [DllImport("gdi32.dll", ExactSpelling = true, SetLastError = true)]
        public static extern bool DeleteObject(IntPtr hObject);

        [DllImport("gdi32.dll", SetLastError = true)]
        public static extern IntPtr CreateDIBSection(
            IntPtr hdc, ref BITMAPINFOHEADER pbmi, uint iUsage,
            out IntPtr ppvBits, IntPtr hSection, uint dwOffset);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetObject(IntPtr hgdiobj, int cbBuffer, ref BITMAP lpvObject);

        [DllImport("user32.dll")]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll")]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool SetSystemCursor(IntPtr hcur, uint id);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetCursorInfo(ref CURSORINFO pci);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO piconinfo);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool DrawIconEx(
            IntPtr hdc, int xLeft, int yTop, IntPtr hIcon,
            int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(
            uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT pt);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, int Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool OpenProcessToken(IntPtr ProcessHandle, uint DesiredAccess, out IntPtr TokenHandle);

        [DllImport("advapi32.dll", SetLastError = true)]
        public static extern bool GetTokenInformation(
            IntPtr TokenHandle, int TokenInformationClass,
            out TOKEN_ELEVATION TokenInformation, int TokenInformationLength, out int ReturnLength);

        [DllImport("Magnification.dll", SetLastError = true)]
        public static extern bool MagInitialize();

        [DllImport("Magnification.dll", SetLastError = true)]
        public static extern bool MagUninitialize();

        [DllImport("Magnification.dll", SetLastError = true)]
        public static extern bool MagShowSystemCursor(bool fShowCursor);

        public static bool IsCurrentProcessElevated()
        {
            IntPtr tok = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(Process.GetCurrentProcess().Handle, TOKEN_QUERY, out tok))
                    return false;
                TOKEN_ELEVATION elev;
                int cb;
                if (GetTokenInformation(tok, TokenElevation, out elev, Marshal.SizeOf(typeof(TOKEN_ELEVATION)), out cb))
                    return elev.TokenIsElevated != 0;
            }
            catch { }
            finally { if (tok != IntPtr.Zero) CloseHandle(tok); }
            return false;
        }

        public static bool IsWindowElevated(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return false;
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero)
            {
                // Access denied generally means a higher-integrity / protected process!
                return true;
            }
            IntPtr tok = IntPtr.Zero;
            try
            {
                if (!OpenProcessToken(hProc, TOKEN_QUERY, out tok))
                    return true;
                TOKEN_ELEVATION elev;
                int cb;
                if (GetTokenInformation(tok, TokenElevation, out elev, Marshal.SizeOf(typeof(TOKEN_ELEVATION)), out cb))
                    return elev.TokenIsElevated != 0;
                return false;
            }
            catch { return true; }
            finally
            {
                if (tok != IntPtr.Zero) CloseHandle(tok);
                CloseHandle(hProc);
            }
        }
    }

    // =========================================================================
    // Pure C# Multi-Size .ANI / .CUR Sprite Loader (Pre-multiplied HBITMAPs)
    // =========================================================================
    internal sealed class CursorSpriteSet : IDisposable
    {
        public int Size;
        public int HotX;
        public int HotY;
        public IntPtr[] HBitmaps;

        public void Dispose()
        {
            if (HBitmaps != null)
            {
                for (int i = 0; i < HBitmaps.Length; i++)
                {
                    if (HBitmaps[i] != IntPtr.Zero)
                    {
                        NativeWin32.DeleteObject(HBitmaps[i]);
                        HBitmaps[i] = IntPtr.Zero;
                    }
                }
            }
        }
    }

    internal static class AniSpriteLoader
    {
        public static CursorSpriteSet Load(string filePath, int targetSize)
        {
            if (!File.Exists(filePath)) return null;
            byte[] data = File.ReadAllBytes(filePath);
            if (data.Length < 22) return null;

            List<byte[]> curChunks = new List<byte[]>();
            if (data.Length >= 12 &&
                data[0] == (byte)'R' && data[1] == (byte)'I' && data[2] == (byte)'F' && data[3] == (byte)'F' &&
                data[8] == (byte)'A' && data[9] == (byte)'C' && data[10] == (byte)'O' && data[11] == (byte)'N')
            {
                ExtractAniIcons(data, 12, data.Length, curChunks);
            }
            else
            {
                curChunks.Add(data);
            }

            if (curChunks.Count == 0) return null;

            int resolvedSize = targetSize;
            int hotX = 0, hotY = 0;
            List<IntPtr> hbmps = new List<IntPtr>(curChunks.Count);

            for (int i = 0; i < curChunks.Count; i++)
            {
                int fw, fhx, fhy;
                IntPtr hbmp = DecodeCurEntryToPremulHBitmap(curChunks[i], targetSize, out fw, out fhx, out fhy);
                if (hbmp != IntPtr.Zero)
                {
                    resolvedSize = fw;
                    hotX = fhx;
                    hotY = fhy;
                    hbmps.Add(hbmp);
                }
            }

            if (hbmps.Count == 0) return null;
            return new CursorSpriteSet
            {
                Size = resolvedSize,
                HotX = hotX,
                HotY = hotY,
                HBitmaps = hbmps.ToArray()
            };
        }

        private static void ExtractAniIcons(byte[] data, int offset, int end, List<byte[]> outCurs)
        {
            int pos = offset;
            while (pos + 8 <= end)
            {
                string tag = Encoding.ASCII.GetString(data, pos, 4);
                int chunkSize = BitConverter.ToInt32(data, pos + 4);
                if (chunkSize < 0 || pos + 8 + chunkSize > end) break;

                if (tag == "LIST" && chunkSize >= 4)
                {
                    string listType = Encoding.ASCII.GetString(data, pos + 8, 4);
                    if (listType == "fram")
                    {
                        ExtractAniIcons(data, pos + 12, pos + 8 + chunkSize, outCurs);
                    }
                }
                else if (tag == "icon" && chunkSize > 22)
                {
                    byte[] cur = new byte[chunkSize];
                    Buffer.BlockCopy(data, pos + 8, cur, 0, chunkSize);
                    outCurs.Add(cur);
                }

                pos += 8 + chunkSize + (chunkSize & 1);
            }
        }

        private static IntPtr DecodeCurEntryToPremulHBitmap(
            byte[] cur, int targetSize, out int outW, out int outHotX, out int outHotY)
        {
            outW = targetSize;
            outHotX = 0;
            outHotY = 0;
            if (cur.Length < 22) return IntPtr.Zero;

            int count = BitConverter.ToUInt16(cur, 4);
            if (count == 0 || 6 + count * 16 > cur.Length) return IntPtr.Zero;

            int bestIdx = 0;
            int bestDiff = int.MaxValue;
            int bestW = 32, bestHx = 0, bestHy = 0, bestOff = 0, bestLen = 0;

            for (int i = 0; i < count; i++)
            {
                int eo = 6 + i * 16;
                int w = cur[eo] == 0 ? 256 : cur[eo];
                int h = cur[eo + 1] == 0 ? 256 : cur[eo + 1];
                int hx = BitConverter.ToUInt16(cur, eo + 4);
                int hy = BitConverter.ToUInt16(cur, eo + 6);
                int imgSz = BitConverter.ToInt32(cur, eo + 8);
                int imgOff = BitConverter.ToInt32(cur, eo + 12);
                int diff = Math.Abs(w - targetSize);
                if (w == h && diff < bestDiff && imgOff >= 0 && imgOff + imgSz <= cur.Length)
                {
                    bestDiff = diff;
                    bestIdx = i;
                    bestW = w;
                    bestHx = hx;
                    bestHy = hy;
                    bestOff = imgOff;
                    bestLen = imgSz;
                }
            }
            if (bestLen < 40) return IntPtr.Zero;

            // Check if embedded entry is PNG or BMP DIB
            bool isPng = (bestLen >= 8 && cur[bestOff] == 0x89 && cur[bestOff + 1] == 0x50 &&
                          cur[bestOff + 2] == 0x4E && cur[bestOff + 3] == 0x47);
            if (isPng)
            {
                using (var ms = new MemoryStream(cur, bestOff, bestLen))
                using (var bmp = new Bitmap(ms))
                using (var premul = new Bitmap(bmp.Width, bmp.Height, PixelFormat.Format32bppPArgb))
                {
                    using (Graphics g = Graphics.FromImage(premul))
                    {
                        g.CompositingMode = CompositingMode.SourceCopy;
                        g.DrawImage(bmp, 0, 0, bmp.Width, bmp.Height);
                    }
                    outW = bmp.Width;
                    outHotX = bestHx;
                    outHotY = bestHy;
                    return premul.GetHbitmap(Color.FromArgb(0));
                }
            }

            int biSize = BitConverter.ToInt32(cur, bestOff);
            int biW = BitConverter.ToInt32(cur, bestOff + 4);
            int biH = BitConverter.ToInt32(cur, bestOff + 8);
            int biBpp = BitConverter.ToUInt16(cur, bestOff + 14);
            if (biBpp != 32 || biW <= 0) return IntPtr.Zero;

            int hReal = Math.Abs(biH) / 2;
            if (hReal <= 0) hReal = bestW;
            int pixOff = bestOff + biSize;
            int expectedBytes = biW * hReal * 4;
            if (pixOff + expectedBytes > cur.Length) return IntPtr.Zero;

            // Create top-down 32bpp DIB section and premultiply BGRA directly
            NativeWin32.BITMAPINFOHEADER bmi = new NativeWin32.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf(typeof(NativeWin32.BITMAPINFOHEADER)),
                biWidth = biW,
                biHeight = -hReal, // top-down
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };

            IntPtr screenDc = NativeWin32.GetDC(IntPtr.Zero);
            IntPtr bitsPtr;
            IntPtr hbmp = NativeWin32.CreateDIBSection(screenDc, ref bmi, 0, out bitsPtr, IntPtr.Zero, 0);
            NativeWin32.ReleaseDC(IntPtr.Zero, screenDc);
            if (hbmp == IntPtr.Zero || bitsPtr == IntPtr.Zero) return IntPtr.Zero;

            byte[] dst = new byte[biW * hReal * 4];
            bool bottomUp = (biH > 0);
            for (int y = 0; y < hReal; y++)
            {
                int srcY = bottomUp ? (hReal - 1 - y) : y;
                int srcRow = pixOff + srcY * biW * 4;
                int dstRow = y * biW * 4;
                for (int x = 0; x < biW; x++)
                {
                    int si = srcRow + x * 4;
                    int di = dstRow + x * 4;
                    byte b = cur[si];
                    byte g = cur[si + 1];
                    byte r = cur[si + 2];
                    byte a = cur[si + 3];
                    dst[di] = (byte)((b * a + 127) / 255);
                    dst[di + 1] = (byte)((g * a + 127) / 255);
                    dst[di + 2] = (byte)((r * a + 127) / 255);
                    dst[di + 3] = a;
                }
            }
            Marshal.Copy(dst, 0, bitsPtr, dst.Length);

            outW = biW;
            outHotX = bestHx;
            outHotY = bestHy;
            return hbmp;
        }
    }

    // =========================================================================
    // Two-Tier Document & App-Private Cursor Recognizer
    // (Exact FNV-1a 64-bit Fingerprint Table + Universal Geometric Classifier)
    // =========================================================================
    internal sealed class AppCursorRecognizer : IDisposable
    {
        private readonly HashSet<IntPtr> _systemHandles = new HashSet<IntPtr>();
        private readonly Dictionary<IntPtr, string> _handleCache = new Dictionary<IntPtr, string>();
        private readonly Dictionary<ulong, string> _exactHashes = new Dictionary<ulong, string>();

        private IntPtr _memDc;
        private IntPtr _dibBmp;
        private IntPtr _oldBmp;
        private IntPtr _dibBits;
        private readonly byte[] _bufBlack = new byte[32 * 32 * 4];
        private readonly byte[] _bufWhite = new byte[32 * 32 * 4];
        private readonly byte[] _zeros = new byte[32 * 32 * 4];
        private readonly byte[] _ones = new byte[32 * 32 * 4];
        private readonly byte[] _grid = new byte[32 * 32];

        public AppCursorRecognizer()
        {
            for (int i = 0; i < _ones.Length; i++) _ones[i] = 255;

            IntPtr screenDc = NativeWin32.GetDC(IntPtr.Zero);
            _memDc = NativeWin32.CreateCompatibleDC(screenDc);
            var bmi = new NativeWin32.BITMAPINFOHEADER
            {
                biSize = (uint)Marshal.SizeOf(typeof(NativeWin32.BITMAPINFOHEADER)),
                biWidth = 32,
                biHeight = -32,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = 0
            };
            _dibBmp = NativeWin32.CreateDIBSection(_memDc, ref bmi, 0, out _dibBits, IntPtr.Zero, 0);
            _oldBmp = NativeWin32.SelectObject(_memDc, _dibBmp);
            NativeWin32.ReleaseDC(IntPtr.Zero, screenDc);

            RefreshSystemCursorHandles();
            PopulateExactHashTable();
        }

        public void RefreshSystemCursorHandles()
        {
            _systemHandles.Clear();
            _handleCache.Clear();
            int[] stdIds =
            {
                32512, 32513, 32514, 32515, 32516, 32631,
                32642, 32643, 32644, 32645, 32646, 32648,
                32649, 32650, 32651, 32671, 32672
            };
            foreach (int id in stdIds)
            {
                IntPtr h = NativeWin32.LoadCursor(IntPtr.Zero, new IntPtr(id));
                if (h != IntPtr.Zero) _systemHandles.Add(h);
            }
        }

        private void PopulateExactHashTable()
        {
            // Auto-harvested 395 multi-DPI (32/40/48/64px) exact fingerprints across
            // WPS (public_res.rcc 161 .cur + kshell.dll 86 + libcef.dll), RichEdit, OLE, comctl32, Chrome, Edge, Feishu, WinScroll
            _exactHashes[0x2c9ace127a6a087bUL] = "01_normal.ani"; // WPS CURSOR_MoveToControlPoint.cur@nat
            _exactHashes[0x5fe88c660bb75048UL] = "01_normal.ani"; // kshell.dll#177@64
            _exactHashes[0x75363a694cef3cc8UL] = "01_normal.ani"; // WPS CURSOR_SelectObject.cur@nat
            _exactHashes[0x7cd3014d7bc2608fUL] = "01_normal.ani"; // WPS CURSOR_EditPointMoveToNotPoint.cur@nat
            _exactHashes[0x89a4d453ac4cc416UL] = "01_normal.ani"; // WPS CURSOR_MoveNormal.cur@nat
            _exactHashes[0x931cf1e04fef8176UL] = "01_normal.ani"; // WPS CURSOR_MoveNormal.cur@40
            _exactHashes[0x980cc475c3941bc4UL] = "01_normal.ani"; // WPS CURSOR_EditVertex.cur@nat
            _exactHashes[0xa8655938748f4f59UL] = "01_normal.ani"; // WPS CURSOR_MoveNormal.cur@48
            _exactHashes[0xc15f6fcfdc190b61UL] = "01_normal.ani"; // kshell.dll#151@64
            _exactHashes[0xccfcab770f579bd2UL] = "01_normal.ani"; // WPS CURSOR_MoveNormal.cur@64
            _exactHashes[0xd6930ad4dfc00b95UL] = "01_normal.ani"; // WPS CURSOR_EditPointMoveToPoint.cur@nat
            _exactHashes[0xdf0da94e9f47336fUL] = "01_normal.ani"; // kshell.dll#177@48
            _exactHashes[0xe80b7b29fc242b89UL] = "01_normal.ani"; // kshell.dll#151@48
            _exactHashes[0x0989be95a445da25UL] = "05_precision.ani"; // kshell.dll#116@48
            _exactHashes[0x54405ffe466b5244UL] = "05_precision.ani"; // kshell.dll#111@48
            _exactHashes[0x60edc115cee6317bUL] = "05_precision.ani"; // WPS CURSOR_CreateConnector.cur@nat
            _exactHashes[0x82a6ee2790accebaUL] = "05_precision.ani"; // WPS CURSOR_HorizontalLockArea.cur@nat
            _exactHashes[0x90235daffbdab248UL] = "05_precision.ani"; // WPS CURSOR_InsertLine.cur@nat
            _exactHashes[0x94a9e6731961144fUL] = "05_precision.ani"; // WPS CURSOR_InsertRectangle.cur@nat
            _exactHashes[0x9515acc5823d18daUL] = "05_precision.ani"; // kshell.dll#125@48
            _exactHashes[0xaf3e10dd31c7da0fUL] = "05_precision.ani"; // WPS CURSOR_InsertRoundRect.cur@nat
            _exactHashes[0xb6ced5ef8a949862UL] = "05_precision.ani"; // WPS CURSOR_CreateHorizontalTextbox.cur@nat
            _exactHashes[0xb896640e1feba869UL] = "05_precision.ani"; // kshell.dll#116@64
            _exactHashes[0xc753f52cb3bfc09eUL] = "05_precision.ani"; // WPS CURSOR_FillCell.cur@nat
            _exactHashes[0xc8fb7c98fd15771dUL] = "05_precision.ani"; // kshell.dll#111@64
            _exactHashes[0xddef28d6c4751283UL] = "05_precision.ani"; // WPS CURSOR_InsertEllipse.cur@nat
            _exactHashes[0xde9e54af7e6c16d5UL] = "05_precision.ani"; // WPS CURSOR_DrawAutoShape.cur@nat
            _exactHashes[0xe1ecf5e41e2d1c3eUL] = "05_precision.ani"; // WPS CURSOR_CreateVerticalTextbox.cur@nat
            _exactHashes[0xe821ebd4bafeda5dUL] = "05_precision.ani"; // kshell.dll#125@64
            _exactHashes[0x03113696197fe405UL] = "06_text.ani"; // WPS CURSOR_WrapLeft.cur@nat
            _exactHashes[0x087bc6ee1ad7f781UL] = "06_text.ani"; // kshell.dll#122@48
            _exactHashes[0x08c6fe90316188e1UL] = "06_text.ani"; // kshell.dll#131@48
            _exactHashes[0x1dd1750e0d7986c6UL] = "06_text.ani"; // WPS CURSOR_LeftHeaderSelectText.cur@nat
            _exactHashes[0x30a2181cb0a55307UL] = "06_text.ani"; // WPS CURSOR_TextNomal.cur@nat
            _exactHashes[0x32340e31bfd1723eUL] = "06_text.ani"; // WPS CURSOR_CenterAlign.cur@nat
            _exactHashes[0x343f83f3ab60898fUL] = "06_text.ani"; // kshell.dll#131@64
            _exactHashes[0x38a6e7c53d80cb4bUL] = "06_text.ani"; // kshell.dll#195@64
            _exactHashes[0x3d37421cfaecfc57UL] = "06_text.ani"; // kshell.dll#129@48
            _exactHashes[0x43f756d22a434127UL] = "06_text.ani"; // msftedit.dll#106@nat
            _exactHashes[0x499064bfbbb83375UL] = "06_text.ani"; // kshell.dll#174@64
            _exactHashes[0x49df37248e8d58c3UL] = "06_text.ani"; // WPS CURSOR_EnterHorizontalText.cur@nat
            _exactHashes[0x4dbfb076b804fdd6UL] = "06_text.ani"; // WPS CURSOR_RightAlign.cur@nat
            _exactHashes[0x60a4ea52f75da6d4UL] = "06_text.ani"; // kshell.dll#195@48
            _exactHashes[0x699a33843d3562a5UL] = "06_text.ani"; // kshell.dll#122@64
            _exactHashes[0xa05ce6a580cff3cfUL] = "06_text.ani"; // kshell.dll#174@48
            _exactHashes[0xb04434b7e170bb78UL] = "06_text.ani"; // WPS CURSOR_LeftIndnent.cur@nat
            _exactHashes[0xdbf4a4a9e0dcc4dfUL] = "06_text.ani"; // WPS CURSOR_LeftAlign.cur@nat
            _exactHashes[0xeaed617de96d9fb6UL] = "06_text.ani"; // WPS CURSOR_WrapRight.cur@nat
            _exactHashes[0xf0c8cf53f8871d85UL] = "06_text.ani"; // kshell.dll#129@64
            _exactHashes[0x12f8fa69b0026edbUL] = "07_handwriting.ani"; // kshell.dll#187@64
            _exactHashes[0x2ce51bd3a0c8c111UL] = "07_handwriting.ani"; // kshell.dll#117@48
            _exactHashes[0x2defce259300bfcfUL] = "07_handwriting.ani"; // WPS CURSOR_InkWaterColorPen.cur@nat
            _exactHashes[0x317d8892ba5c5dd7UL] = "07_handwriting.ani"; // WPS CURSOR_TableDrawLine.cur@nat
            _exactHashes[0x436872fa820ab8aeUL] = "07_handwriting.ani"; // WPS CURSOR_DrawCurve.cur@nat
            _exactHashes[0x4d2df2ad33890098UL] = "07_handwriting.ani"; // kshell.dll#187@48
            _exactHashes[0x5091a7956f467912UL] = "07_handwriting.ani"; // WPS CURSOR_InkHline.cur@nat
            _exactHashes[0x600880022a804b35UL] = "07_handwriting.ani"; // WPS CURSOR_BallpointPen.cur@nat
            _exactHashes[0x683718cd02cf6cdeUL] = "07_handwriting.ani"; // kshell.dll#211@32
            _exactHashes[0x6a745a2aaaee3da4UL] = "07_handwriting.ani"; // kshell.dll#211@nat
            _exactHashes[0x817a1699acc6e632UL] = "07_handwriting.ani"; // kshell.dll#186@64
            _exactHashes[0x871c25cca5edf6ebUL] = "07_handwriting.ani"; // WPS CURSOR_FluorescentPen.cur@nat
            _exactHashes[0x8c81fa80da103fe3UL] = "07_handwriting.ani"; // kshell.dll#186@48
            _exactHashes[0x91a8eebd3a10b708UL] = "07_handwriting.ani"; // WPS CURSOR_TableDrawGrid.cur@nat
            _exactHashes[0x9d176223ab401c16UL] = "07_handwriting.ani"; // WPS CURSOR_InkDraw.cur@nat
            _exactHashes[0xb7fab92f7016791bUL] = "07_handwriting.ani"; // WPS CURSOR_WatercolorPen.cur@nat
            _exactHashes[0xc47e1f7849e62812UL] = "07_handwriting.ani"; // kshell.dll#211@48
            _exactHashes[0xc923078e4dd8da5dUL] = "07_handwriting.ani"; // WPS CURSOR_InkVline.cur@nat
            _exactHashes[0xf0d61964579efab8UL] = "07_handwriting.ani"; // WPS CURSOR_TableDrawTable.cur@nat
            _exactHashes[0xf9c53f5397fe7d49UL] = "07_handwriting.ani"; // kshell.dll#117@64
            _exactHashes[0xf9d57c1927d24985UL] = "07_handwriting.ani"; // WPS CURSOR_InkNiteWriterPen.cur@nat
            _exactHashes[0x1dc0150cd6301901UL] = "08_unavailable.ani"; // ole32.dll#1@64
            _exactHashes[0x4ece90c63df65b3aUL] = "08_unavailable.ani"; // WPS CURSOR_MoveObjectToRefuse.cur@nat
            _exactHashes[0x882dc115c42eb13aUL] = "08_unavailable.ani"; // WPS CURSOR_PTRemoveField.cur@nat
            _exactHashes[0x95c8c76ff782ad66UL] = "08_unavailable.ani"; // riched20.dll#111@nat
            _exactHashes[0xbdad5daa67a8d1bdUL] = "08_unavailable.ani"; // kshell.dll#143@48
            _exactHashes[0xe6241b7d668757f7UL] = "08_unavailable.ani"; // ole32.dll#1@nat
            _exactHashes[0xf24e53e12e66b0b5UL] = "08_unavailable.ani"; // kshell.dll#143@64
            _exactHashes[0x33415e18c4b19015UL] = "09_vertical.ani"; // chrome.dll#50119@48
            _exactHashes[0x3687541916bf64e4UL] = "09_vertical.ani"; // WPS CURSOR_ClipBottom.cur@nat
            _exactHashes[0x433608ca5fe22e73UL] = "09_vertical.ani"; // kshell.dll#137@64
            _exactHashes[0x515a0c30159bbe4cUL] = "09_vertical.ani"; // WPS CURSOR_ClipTop.cur@nat
            _exactHashes[0x63e537edd265036cUL] = "09_vertical.ani"; // msftedit.dll#113@nat
            _exactHashes[0x9589ff1554a6bf42UL] = "09_vertical.ani"; // WPS CURSOR_MoveHorizontalReferLine.cur@nat
            _exactHashes[0x9a798e13c5e6922cUL] = "09_vertical.ani"; // WPS CURSOR_MoveHeightScale.cur@nat
            _exactHashes[0x9a8743577a1ad9caUL] = "09_vertical.ani"; // chrome.dll#50119@64
            _exactHashes[0xb1d8133b5af053d9UL] = "09_vertical.ani"; // WinScroll#32652
            _exactHashes[0xb32c5179951d8f0dUL] = "09_vertical.ani"; // chrome.dll#50119@nat
            _exactHashes[0xebe5c22a70a5bc8dUL] = "09_vertical.ani"; // kshell.dll#137@48
            _exactHashes[0x2142509d7985d03dUL] = "10_horizontal.ani"; // kshell.dll#157@48
            _exactHashes[0x27b3ed86c3176117UL] = "10_horizontal.ani"; // WinScroll#32653
            _exactHashes[0x61c4f2c5a9cc9d8bUL] = "10_horizontal.ani"; // WPS CURSOR_ClipRight.cur@nat
            _exactHashes[0x86e125b40c7839cdUL] = "10_horizontal.ani"; // chrome.dll#50118@48
            _exactHashes[0x8f0235d3ca77f08dUL] = "10_horizontal.ani"; // chrome.dll#50118@nat
            _exactHashes[0xd3b37b57d0f81595UL] = "10_horizontal.ani"; // WPS CURSOR_MoveWidthScale.cur@nat
            _exactHashes[0xdfa91bc2cfcd922bUL] = "10_horizontal.ani"; // WPS CURSOR_ClipLeft.cur@nat
            _exactHashes[0xe4d3d785eadaaaccUL] = "10_horizontal.ani"; // WPS CURSOR_MoveVerticalReferLine.cur@nat
            _exactHashes[0xe605e08804dd2109UL] = "10_horizontal.ani"; // kshell.dll#157@64
            _exactHashes[0xf152f070e480a26aUL] = "10_horizontal.ani"; // chrome.dll#50118@64
            _exactHashes[0xff2e4dbe4cd4069cUL] = "10_horizontal.ani"; // msftedit.dll#112@nat
            _exactHashes[0x05a9a42614f3a572UL] = "11_diagonal1.ani"; // WPS CURSOR_CornerHideWhiteSpace.cur@48
            _exactHashes[0x063870615a236e80UL] = "11_diagonal1.ani"; // WPS CURSOR_CornerShowWhiteSpace.cur@48
            _exactHashes[0x077fbc0268ee4083UL] = "11_diagonal1.ani"; // msftedit.dll#121@nat
            _exactHashes[0x105e8e8670337be4UL] = "11_diagonal1.ani"; // chrome.dll#50124@48
            _exactHashes[0x1d291a6d9a306e88UL] = "11_diagonal1.ani"; // WPS CURSOR_MouseWheelLT.cur@nat
            _exactHashes[0x2aa06f97108d567dUL] = "11_diagonal1.ani"; // WPS CURSOR_ClipTopLeft.cur@nat
            _exactHashes[0x3d2c5904144d6282UL] = "11_diagonal1.ani"; // chrome.dll#50124@nat
            _exactHashes[0x4779ede16488c1ebUL] = "11_diagonal1.ani"; // chrome.dll#50124@64
            _exactHashes[0x4c4fa65b8e53d244UL] = "11_diagonal1.ani"; // WPS CURSOR_MouseWheelRB.cur@nat
            _exactHashes[0x55a0447a6e41c474UL] = "11_diagonal1.ani"; // WPS CURSOR_CornerShowWhiteSpace.cur@40
            _exactHashes[0x5dc9f58de58909eeUL] = "11_diagonal1.ani"; // chrome.dll#50122@48
            _exactHashes[0x63b5a6f2b99c30ceUL] = "11_diagonal1.ani"; // msftedit.dll#118@nat
            _exactHashes[0x6c46be9df5f8f4dbUL] = "11_diagonal1.ani"; // WPS CURSOR_CornerHideWhiteSpace.cur@32
            _exactHashes[0x8897bdd588e4f3cdUL] = "11_diagonal1.ani"; // WinScroll#32662
            _exactHashes[0x8c076fa380c944c0UL] = "11_diagonal1.ani"; // WPS CURSOR_CornerShowWhiteSpace.cur@32
            _exactHashes[0xa15a4e78adda69abUL] = "11_diagonal1.ani"; // chrome.dll#50122@64
            _exactHashes[0xb0c21b0cd89f6509UL] = "11_diagonal1.ani"; // WPS CURSOR_ClipBottomRight.cur@nat
            _exactHashes[0xb4b642e60ebb797eUL] = "11_diagonal1.ani"; // WinScroll#32659
            _exactHashes[0xbbfc697fa7eb60b0UL] = "11_diagonal1.ani"; // WPS CURSOR_MoveRightBottomScale.cur@nat
            _exactHashes[0xc41804616f587c27UL] = "11_diagonal1.ani"; // kshell.dll#145@48
            _exactHashes[0xd0017a0b2a68dfc9UL] = "11_diagonal1.ani"; // WPS CURSOR_CornerHideWhiteSpace.cur@nat
            _exactHashes[0xd091fe3f4dbee228UL] = "11_diagonal1.ani"; // WPS CURSOR_CornerHideWhiteSpace.cur@40
            _exactHashes[0xd97b6ebaf60e082dUL] = "11_diagonal1.ani"; // WPS CURSOR_CornerShowWhiteSpace.cur@nat
            _exactHashes[0xed0b164dd654a478UL] = "11_diagonal1.ani"; // chrome.dll#50122@nat
            _exactHashes[0xede29aa8022c6235UL] = "11_diagonal1.ani"; // kshell.dll#145@64
            _exactHashes[0x42a8ced9f616729eUL] = "12_diagonal2.ani"; // chrome.dll#50125@64
            _exactHashes[0x44d258cfc2027f8aUL] = "12_diagonal2.ani"; // kshell.dll#140@48
            _exactHashes[0x6be2f9fdfa3eea03UL] = "12_diagonal2.ani"; // msftedit.dll#119@nat
            _exactHashes[0x7470e15238f813e0UL] = "12_diagonal2.ani"; // chrome.dll#50121@48
            _exactHashes[0x7644a10233b53db0UL] = "12_diagonal2.ani"; // msftedit.dll#116@nat
            _exactHashes[0x76c0d4a699717a6cUL] = "12_diagonal2.ani"; // WinScroll#32661
            _exactHashes[0x7888cd56346dd508UL] = "12_diagonal2.ani"; // WPS CURSOR_MoveLeftBottomScale.cur@nat
            _exactHashes[0x85d09c795a56a789UL] = "12_diagonal2.ani"; // WPS CURSOR_MouseWheelLB.cur@nat
            _exactHashes[0x86b97be52a2a6eb2UL] = "12_diagonal2.ani"; // chrome.dll#50125@48
            _exactHashes[0x8a3df68bc3520a6eUL] = "12_diagonal2.ani"; // chrome.dll#50121@nat
            _exactHashes[0x8be89c2ee9e5048aUL] = "12_diagonal2.ani"; // WPS CURSOR_ClipTopRight.cur@nat
            _exactHashes[0x937fe82f21b8c985UL] = "12_diagonal2.ani"; // kshell.dll#140@64
            _exactHashes[0x9fb521e0e3cba2acUL] = "12_diagonal2.ani"; // chrome.dll#50125@nat
            _exactHashes[0xa049dd292a840cd8UL] = "12_diagonal2.ani"; // chrome.dll#50121@64
            _exactHashes[0xa3a65e30f0c94cfeUL] = "12_diagonal2.ani"; // WinScroll#32660
            _exactHashes[0xd48dfa3c855e12ddUL] = "12_diagonal2.ani"; // WPS CURSOR_MouseWheelRT.cur@nat
            _exactHashes[0xf2248d6058ec0662UL] = "12_diagonal2.ani"; // WPS CURSOR_ClipBottomLeft.cur@nat
            _exactHashes[0x1577856efc35950fUL] = "13_move.ani"; // comctl32.dll#106@nat
            _exactHashes[0x287966cccec0c374UL] = "13_move.ani"; // WPS CURSOR_MoveSplitAcross.cur@nat
            _exactHashes[0x2abb6711cc9e4402UL] = "13_move.ani"; // WPS CURSOR_MoveColSpitLine.cur@nat
            _exactHashes[0x2fd3ea28f7c4eb3dUL] = "13_move.ani"; // WPS CURSOR_PTMoveField.cur@nat
            _exactHashes[0x3442943e71a37f5dUL] = "13_move.ani"; // chrome.dll#50117@48
            _exactHashes[0x3f53eea3c2c9c67cUL] = "13_move.ani"; // WPS CURSOR_MoveObject.cur@nat
            _exactHashes[0x6ae7d69495e4c14aUL] = "13_move.ani"; // kshell.dll#146@48
            _exactHashes[0x6f7d0ae71cfbc144UL] = "13_move.ani"; // chrome.dll#50117@64
            _exactHashes[0x8966d58ae6568abcUL] = "13_move.ani"; // msftedit.dll#114@nat
            _exactHashes[0x8f0cd608b642255aUL] = "13_move.ani"; // WPS CURSOR_SelectObjectAnchor.cur@nat
            _exactHashes[0x9629da412999d8d5UL] = "13_move.ani"; // kshell.dll#146@64
            _exactHashes[0x9f5df3a84824b8fcUL] = "13_move.ani"; // WinScroll#32654
            _exactHashes[0xa56e99e5d66a60e5UL] = "13_move.ani"; // kshell.dll#135@64
            _exactHashes[0xaba3401ce53a25bfUL] = "13_move.ani"; // comctl32.dll#106@64
            _exactHashes[0xabcb5e45959a2a58UL] = "13_move.ani"; // WPS CURSOR_MouseWheelDown.cur@nat
            _exactHashes[0xb49a679f426c19d5UL] = "13_move.ani"; // chrome.dll#50117@nat
            _exactHashes[0xb88bf151ecef547aUL] = "13_move.ani"; // comctl32.dll#106@48
            _exactHashes[0xba53e76aa13c0079UL] = "13_move.ani"; // kshell.dll#142@64
            _exactHashes[0xbfdd86abdae2f732UL] = "13_move.ani"; // WPS CURSOR_MoveRowSpitLine.cur@nat
            _exactHashes[0xc3bf631f907015dbUL] = "13_move.ani"; // WPS CURSOR_EditPointMoveObject.cur@nat
            _exactHashes[0xd09fc5c0763e63c5UL] = "13_move.ani"; // WPS CURSOR_PressMoveTableControlPoint.cur@nat
            _exactHashes[0xd1c77e936b1f4b21UL] = "13_move.ani"; // kshell.dll#135@48
            _exactHashes[0xd992c91d4a48b68cUL] = "13_move.ani"; // kshell.dll#164@48
            _exactHashes[0xdb635312810bbcf0UL] = "13_move.ani"; // WPS CURSOR_LockedAnchor.cur@nat
            _exactHashes[0xe0da9df3043dd451UL] = "13_move.ani"; // kshell.dll#164@64
            _exactHashes[0xfcaedb3777face1fUL] = "13_move.ani"; // kshell.dll#142@48
            _exactHashes[0x474b4bdd41661d41UL] = "14_alternate.ani"; // WPS CURSOR_MouseWheelTop.cur@nat
            _exactHashes[0x4d3bff8a65253f93UL] = "14_alternate.ani"; // chrome.dll#50120@48
            _exactHashes[0x5704509fc03bae25UL] = "14_alternate.ani"; // WPS CURSOR_SelTableColYet.cur@nat
            _exactHashes[0x6efd6a7f628ce960UL] = "14_alternate.ani"; // WinScroll#32655
            _exactHashes[0x854343a709d91995UL] = "14_alternate.ani"; // chrome.dll#50120@nat
            _exactHashes[0x8a3e90bea2fe04e7UL] = "14_alternate.ani"; // kshell.dll#181@64
            _exactHashes[0x9ea9cdb1af47c362UL] = "14_alternate.ani"; // msftedit.dll#117@nat
            _exactHashes[0xacdec4334e1ba779UL] = "14_alternate.ani"; // chrome.dll#50120@64
            _exactHashes[0xedce9fd08bbcee74UL] = "14_alternate.ani"; // kshell.dll#181@48
            _exactHashes[0x19ee17bede84a28dUL] = "15_link.ani"; // WPS CURSOR_MoveLinkAreaClick.cur@nat
            _exactHashes[0x1ec49bdfddd93c6dUL] = "15_link.ani"; // WPS CURSOR_MoveToLinkedArea.cur@nat
            _exactHashes[0x463f13c076f4323bUL] = "15_link.ani"; // WPS CURSOR_MoveLinkAreaNormal.cur@nat
            _exactHashes[0x6571b4e14ac79118UL] = "15_link.ani"; // WPS CURSOR_MoveUrlAreaNormal.cur@nat
            _exactHashes[0x7f43f276c2e9f31eUL] = "15_link.ani"; // WPS CURSOR_MoveUrlAreaClick.cur@nat
            _exactHashes[0x82a2df6b6b09b93dUL] = "15_link.ani"; // kshell.dll#152@48
            _exactHashes[0xbe34c053246045adUL] = "15_link.ani"; // kshell.dll#152@64
            _exactHashes[0xc648f2cae0dbb909UL] = "15_link.ani"; // riched20.dll#105@nat
            _exactHashes[0x1221bb81ed1770c9UL] = "18_right_arrow.ani"; // WPS CURSOR_MoveDocumentLeft_mac.cur@nat
            _exactHashes[0x1fdedc62e4d80297UL] = "18_right_arrow.ani"; // WPS CURSOR_MoveDocumentLeft_mac.cur@40
            _exactHashes[0x3cc36a506c16b20dUL] = "18_right_arrow.ani"; // WPS CURSOR_MoveCellBorder.cur@nat
            _exactHashes[0x5e9c8d664cab4a72UL] = "18_right_arrow.ani"; // WPS CURSOR_MoveDocumentLeft_mac.cur@32
            _exactHashes[0x6e8ce90bba83a6eaUL] = "18_right_arrow.ani"; // kshell.dll#136@48
            _exactHashes[0x9965cbdbae193b7aUL] = "18_right_arrow.ani"; // WPS CURSOR_MoveDocumentLeft.cur@nat
            _exactHashes[0xb8823ba22a74f304UL] = "18_right_arrow.ani"; // kshell.dll#136@64
            _exactHashes[0xe0b0f483cc64d297UL] = "18_right_arrow.ani"; // WPS CURSOR_MoveDocumentLeft_mac.cur@48
            _exactHashes[0xf59caa937c0cbcfaUL] = "18_right_arrow.ani"; // WPS CURSOR_MoveDocumentLeft_mac.cur@64
            _exactHashes[0x00845f7eb203a475UL] = "19_col_resize.ani"; // WPS CURSOR_SetCellWidthAdjustNone.cur@nat
            _exactHashes[0x0530768d2eb8fd9fUL] = "19_col_resize.ani"; // kshell.dll#127@48
            _exactHashes[0x0ceb4210218e4043UL] = "19_col_resize.ani"; // kshell.dll#183@64
            _exactHashes[0x104a4ce67e2b9062UL] = "19_col_resize.ani"; // kshell.dll#148@48
            _exactHashes[0x129aeefb3eaa51f0UL] = "19_col_resize.ani"; // kshell.dll#183@nat
            _exactHashes[0x174b25097460e1e2UL] = "19_col_resize.ani"; // Feishu.exe#61222@nat
            _exactHashes[0x2ca1b35e87814b2fUL] = "19_col_resize.ani"; // WPS CURSOR_SetCellWidthAdjustProportional.cur@nat
            _exactHashes[0x3e71dca9de38ed96UL] = "19_col_resize.ani"; // kshell.dll#184@nat
            _exactHashes[0x63c89255308d436dUL] = "19_col_resize.ani"; // kshell.dll#184@64
            _exactHashes[0x64ec3b96626d532dUL] = "19_col_resize.ani"; // msftedit.dll#131@nat
            _exactHashes[0x6958e8d967c51c53UL] = "19_col_resize.ani"; // comctl32.dll#107@64
            _exactHashes[0x69c95b615bb57391UL] = "19_col_resize.ani"; // kshell.dll#148@64
            _exactHashes[0x75ef97bfa22c2471UL] = "19_col_resize.ani"; // kshell.dll#127@64
            _exactHashes[0x7e52facb6fe597bbUL] = "19_col_resize.ani"; // comctl32.dll#107@nat
            _exactHashes[0x8028f0cf5a4ab600UL] = "19_col_resize.ani"; // WPS CURSOR_SetCellWidthAdjustFirstColumn.cur@nat
            _exactHashes[0x880210109697201eUL] = "19_col_resize.ani"; // Feishu.exe#61222@32
            _exactHashes[0x8b0f6dbdf3b18e28UL] = "19_col_resize.ani"; // WPS CURSOR_HorizontalHangingIndent.cur@nat
            _exactHashes[0x8fbba22070bcf03dUL] = "19_col_resize.ani"; // kshell.dll#128@48
            _exactHashes[0x9acf5c8ba330f908UL] = "19_col_resize.ani"; // kshell.dll#185@64
            _exactHashes[0x9cfdd68d177550baUL] = "19_col_resize.ani"; // WPS CURSOR_MoveTableColArea.cur@nat
            _exactHashes[0xae04921c254ed7d8UL] = "19_col_resize.ani"; // kshell.dll#185@nat
            _exactHashes[0xb290ff919a618a04UL] = "19_col_resize.ani"; // WPS CURSOR_HorizontalFirstIndent.cur@nat
            _exactHashes[0xca969471a93a5727UL] = "19_col_resize.ani"; // kshell.dll#185@48
            _exactHashes[0xda3849791fb36e01UL] = "19_col_resize.ani"; // kshell.dll#128@64
            _exactHashes[0xe966e77b6554170fUL] = "19_col_resize.ani"; // chrome.dll#50112@nat
            _exactHashes[0xefb448d8168f96c0UL] = "19_col_resize.ani"; // comctl32.dll#107@48
            _exactHashes[0xf3dddccad6a8cc73UL] = "19_col_resize.ani"; // kshell.dll#184@48
            _exactHashes[0xf4a1d169d06dee94UL] = "19_col_resize.ani"; // kshell.dll#183@48
            _exactHashes[0xf7c36e1dd12a6f98UL] = "19_col_resize.ani"; // Feishu.exe#61222@48
            _exactHashes[0x0e3e81770dbe1a9cUL] = "20_row_resize.ani"; // WPS CURSOR_VerticalFirstIndent.cur@nat
            _exactHashes[0x2c2c28e3ae5838a0UL] = "20_row_resize.ani"; // Feishu.exe#61237@nat
            _exactHashes[0x3313dcfdd698e316UL] = "20_row_resize.ani"; // WPS CURSOR_VerticalHangingIndent.cur@nat
            _exactHashes[0x4f175a98b620c59bUL] = "20_row_resize.ani"; // Feishu.exe#61237@48
            _exactHashes[0x50bbac79f8ee30a3UL] = "20_row_resize.ani"; // msftedit.dll#132@nat
            _exactHashes[0x5ba55417053ede2eUL] = "20_row_resize.ani"; // Feishu.exe#61237@32
            _exactHashes[0x60f6773cf5537664UL] = "20_row_resize.ani"; // comctl32.dll#135@48
            _exactHashes[0x71b56b899d8f79b1UL] = "20_row_resize.ani"; // kshell.dll#139@64
            _exactHashes[0x79264bf1d1af3b9bUL] = "20_row_resize.ani"; // comctl32.dll#135@64
            _exactHashes[0x7e2e6940e026906fUL] = "20_row_resize.ani"; // kshell.dll#192@48
            _exactHashes[0x8d333d02216500c1UL] = "20_row_resize.ani"; // kshell.dll#191@64
            _exactHashes[0x94e213b17085948aUL] = "20_row_resize.ani"; // WPS CURSOR_MoveHorizontalScrollBar.cur@nat
            _exactHashes[0xad0f009d61edc7abUL] = "20_row_resize.ani"; // comctl32.dll#135@nat
            _exactHashes[0xc7a5b275440dc557UL] = "20_row_resize.ani"; // kshell.dll#191@48
            _exactHashes[0xcc2ae19eaad32e2aUL] = "20_row_resize.ani"; // chrome.dll#50127@nat
            _exactHashes[0xcc9c6782ac864908UL] = "20_row_resize.ani"; // kshell.dll#192@64
            _exactHashes[0xe0b950fe67c901c6UL] = "20_row_resize.ani"; // kshell.dll#139@48
            _exactHashes[0x0e82828ab385f412UL] = "21_vertical_text.ani"; // Feishu.exe#61238@48
            _exactHashes[0x16fe8988e7426679UL] = "21_vertical_text.ani"; // Feishu.exe#61238@nat
            _exactHashes[0x48cd349a5b347e15UL] = "21_vertical_text.ani"; // msftedit.dll#130@nat
            _exactHashes[0x51be61b7415eac9cUL] = "21_vertical_text.ani"; // WPS CURSOR_EnterVerticalText.cur@nat
            _exactHashes[0x657c8f615e2e8625UL] = "21_vertical_text.ani"; // kshell.dll#124@64
            _exactHashes[0x7509284d26823d7eUL] = "21_vertical_text.ani"; // kshell.dll#124@48
            _exactHashes[0x8a1094680b49f4eeUL] = "21_vertical_text.ani"; // Feishu.exe#61238@32
            _exactHashes[0xa8eab65e9d0c5cd1UL] = "21_vertical_text.ani"; // WPS CURSOR_EnterVerticalFootnote.cur@nat
            _exactHashes[0xb211fe6b5cdd2590UL] = "21_vertical_text.ani"; // WPS CURSOR_TextVNormal.cur@nat
            _exactHashes[0xc702bf3e39207d91UL] = "21_vertical_text.ani"; // chrome.dll#50128@nat
            _exactHashes[0xebdee1a7fb603b86UL] = "21_vertical_text.ani"; // msftedit.dll#129@nat
            _exactHashes[0x143b0b9030090e86UL] = "22_drag_move.ani"; // WPS CURSOR_PressObject.cur@nat
            _exactHashes[0x2955f3147020870eUL] = "22_drag_move.ani"; // ole32.dll#2@nat
            _exactHashes[0x4e5c1c8101d97af7UL] = "22_drag_move.ani"; // comctl32.dll#105@nat
            _exactHashes[0x51a00f4a9c4ec8a4UL] = "22_drag_move.ani"; // kshell.dll#150@48
            _exactHashes[0x6591a1c2671fc531UL] = "22_drag_move.ani"; // WPS CURSOR_MovePictureOutside.cur@nat
            _exactHashes[0x863da3f31aa9cf8eUL] = "22_drag_move.ani"; // msftedit.dll#108@nat
            _exactHashes[0x9a7cb1f02da0b32fUL] = "22_drag_move.ani"; // WPS CURSOR_ClickAndDrag.cur@nat
            _exactHashes[0xb16640e70d86d82cUL] = "22_drag_move.ani"; // kshell.dll#165@64
            _exactHashes[0xbb670f06d264a3f1UL] = "22_drag_move.ani"; // ole32.dll#5@nat
            _exactHashes[0xd13794dd7eabb477UL] = "22_drag_move.ani"; // WPS CURSOR_MoveTextBlock.cur@nat
            _exactHashes[0xd420614406dd3147UL] = "22_drag_move.ani"; // kshell.dll#150@64
            _exactHashes[0xe3d03a5b802e5d12UL] = "22_drag_move.ani"; // ole32.dll#2@64
            _exactHashes[0xe4d4c8a0b954c0d5UL] = "22_drag_move.ani"; // kshell.dll#165@48
            _exactHashes[0xf9a6b59cd1a324a6UL] = "22_drag_move.ani"; // ole32.dll#2@48
            _exactHashes[0x01cc149fc049f738UL] = "23_drag_copy.ani"; // Feishu.exe#61223@nat
            _exactHashes[0x12a9ba5dc8fb8f46UL] = "23_drag_copy.ani"; // Feishu.exe#61223@48
            _exactHashes[0x2425b244d2079428UL] = "23_drag_copy.ani"; // kshell.dll#109@64
            _exactHashes[0x37e11164a0ec842bUL] = "23_drag_copy.ani"; // kshell.dll#109@48
            _exactHashes[0x4478ebdcc2e964b4UL] = "23_drag_copy.ani"; // chrome.dll#50113@nat
            _exactHashes[0x4a605ff7a7536964UL] = "23_drag_copy.ani"; // ole32.dll#3@64
            _exactHashes[0x560f52c42e06549cUL] = "23_drag_copy.ani"; // WPS CURSOR_CopyObject.cur@nat
            _exactHashes[0x838b2c73154a0ddfUL] = "23_drag_copy.ani"; // WPS CURSOR_CopyFillCell.cur@nat
            _exactHashes[0xaacfacf2bcd062c2UL] = "23_drag_copy.ani"; // comctl32.dll#104@nat
            _exactHashes[0xae21d152a1db976bUL] = "23_drag_copy.ani"; // WPS CURSOR_CopyTextBlock.cur@nat
            _exactHashes[0xb8b710d1b55c615fUL] = "23_drag_copy.ani"; // ole32.dll#3@nat
            _exactHashes[0xbbea52efb0585f9cUL] = "23_drag_copy.ani"; // ole32.dll#3@48
            _exactHashes[0xc0f19cab8511273cUL] = "23_drag_copy.ani"; // WPS CURSOR_EditPointCtrlClick.cur@nat
            _exactHashes[0xc48e1060c554e5c0UL] = "23_drag_copy.ani"; // ole32.dll#6@nat
            _exactHashes[0xed08fb3a6b2b9af6UL] = "23_drag_copy.ani"; // Feishu.exe#61223@32
            _exactHashes[0x16586b9ebaf1482fUL] = "24_drag_link.ani"; // ole32.dll#4@48
            _exactHashes[0x4d431ebd8be243b2UL] = "24_drag_link.ani"; // chrome.dll#50110@nat
            _exactHashes[0x581604200d533a4fUL] = "24_drag_link.ani"; // Feishu.exe#61220@nat
            _exactHashes[0x5e3387c2446f0f15UL] = "24_drag_link.ani"; // ole32.dll#4@64
            _exactHashes[0x96032bf2fa74b238UL] = "24_drag_link.ani"; // ole32.dll#4@nat
            _exactHashes[0x997caae04e6fe385UL] = "24_drag_link.ani"; // Feishu.exe#61220@32
            _exactHashes[0xa3385d9a9e8282b4UL] = "24_drag_link.ani"; // ole32.dll#7@nat
            _exactHashes[0xf57fba3bf43acaefUL] = "24_drag_link.ani"; // Feishu.exe#61220@48
            _exactHashes[0x32c93acf9f386844UL] = "25_format_painter.ani"; // WPS CURSOR_PichupHorizontalTextFormat.cur@nat
            _exactHashes[0x38909c34e6b1c22cUL] = "25_format_painter.ani"; // WPS CURSOR_PickupTextboxInfo.cur@40
            _exactHashes[0x487b5d7c019c1b33UL] = "25_format_painter.ani"; // kshell.dll#160@48
            _exactHashes[0x558000f7b2fff987UL] = "25_format_painter.ani"; // WPS CURSOR_PickupTextboxInfo.cur@nat
            _exactHashes[0x7c9629df952b2d38UL] = "25_format_painter.ani"; // kshell.dll#159@48
            _exactHashes[0x8d811f1cbe671dfaUL] = "25_format_painter.ani"; // kshell.dll#159@64
            _exactHashes[0xc2020c741ba35d4aUL] = "25_format_painter.ani"; // kshell.dll#162@64
            _exactHashes[0xd2360cd5cdf144beUL] = "25_format_painter.ani"; // kshell.dll#162@48
            _exactHashes[0xdcb5e8af79f7cd8aUL] = "25_format_painter.ani"; // WPS CURSOR_PichupVerticalTextFormat.cur@nat
            _exactHashes[0xde50d24060158c93UL] = "25_format_painter.ani"; // kshell.dll#160@64
            _exactHashes[0xe49f1d321ea7f2e8UL] = "25_format_painter.ani"; // WPS CURSOR_PickupTextboxInfo.cur@48
            _exactHashes[0xe7b97dd72ebad6d3UL] = "25_format_painter.ani"; // WPS CURSOR_PickupTextboxInfo.cur@32
            _exactHashes[0xee28e4a6636b0b23UL] = "25_format_painter.ani"; // WPS CURSOR_PickupCellFormat.cur@nat
            _exactHashes[0xf09ce2948ee5acaeUL] = "25_format_painter.ani"; // WPS CURSOR_PichupObjectFormat.cur@nat
            _exactHashes[0x2f40717ae0656f84UL] = "26_cell_cross.ani"; // kshell.dll#176@48
            _exactHashes[0x4c39b1ea7e335598UL] = "26_cell_cross.ani"; // chrome.dll#50111@nat
            _exactHashes[0x4c39b2ea7e33574bUL] = "26_cell_cross.ani"; // WPS CURSOR_SelectCell.cur@nat
            _exactHashes[0x5139f53ffdd2c179UL] = "26_cell_cross.ani"; // WPS CURSOR_SelectCell_mac.cur@nat
            _exactHashes[0x5db5f812859b27fdUL] = "26_cell_cross.ani"; // Feishu.exe#61221@32
            _exactHashes[0x85d5b28e0227cc08UL] = "26_cell_cross.ani"; // kshell.dll#176@64
            _exactHashes[0x85f277ae1a148bf7UL] = "26_cell_cross.ani"; // Feishu.exe#61221@nat
            _exactHashes[0xecd4caa82181a95bUL] = "26_cell_cross.ani"; // Feishu.exe#61221@48
            _exactHashes[0x3380248f1f714d3cUL] = "27_zoom_in.ani"; // Feishu.exe#61239@32
            _exactHashes[0x3700c64847e4e662UL] = "27_zoom_in.ani"; // chrome.dll#50129@nat
            _exactHashes[0x373f4446b2458ec3UL] = "27_zoom_in.ani"; // WPS CURSOR_PrintPreviewZoomIn.cur@nat
            _exactHashes[0x4df03dfe5d6ff65fUL] = "27_zoom_in.ani"; // kshell.dll#166@48
            _exactHashes[0x63621fd264f5a262UL] = "27_zoom_in.ani"; // kshell.dll#166@64
            _exactHashes[0xa899ac45728bf49dUL] = "27_zoom_in.ani"; // Feishu.exe#61239@48
            _exactHashes[0xf45e686bb3c57165UL] = "27_zoom_in.ani"; // Feishu.exe#61239@nat
            _exactHashes[0x033290bffd629ccaUL] = "28_zoom_out.ani"; // chrome.dll#50130@nat
            _exactHashes[0x516806d9d8c97721UL] = "28_zoom_out.ani"; // Feishu.exe#61240@nat
            _exactHashes[0x6074e2c183509720UL] = "28_zoom_out.ani"; // Feishu.exe#61240@32
            _exactHashes[0x658632f41de4123bUL] = "28_zoom_out.ani"; // WPS CURSOR_PrintPreviewZoomOut.cur@nat
            _exactHashes[0x98a2fcb354b21c4cUL] = "28_zoom_out.ani"; // Feishu.exe#61240@48
            _exactHashes[0xda479a0351b9cd8bUL] = "28_zoom_out.ani"; // kshell.dll#167@48
            _exactHashes[0xf9f0ad3a7cded5ffUL] = "28_zoom_out.ani"; // kshell.dll#167@64
            _exactHashes[0x6044985363a60fc3UL] = "29_grab.ani"; // Feishu.exe#61224@48
            _exactHashes[0xb0ee5e193cc3f5e8UL] = "29_grab.ani"; // WPS CURSOR_HandToolNormal.cur@nat
            _exactHashes[0xc40b8a5c6d172bc8UL] = "29_grab.ani"; // Feishu.exe#61224@32
            _exactHashes[0xca950606b2feb678UL] = "29_grab.ani"; // Feishu.exe#61224@nat
            _exactHashes[0xd37c5545998cacd2UL] = "29_grab.ani"; // chrome.dll#50114@nat
            _exactHashes[0x4935e8d2004be988UL] = "30_grabbing.ani"; // Feishu.exe#61225@nat
            _exactHashes[0x59b1a6b62089a672UL] = "30_grabbing.ani"; // chrome.dll#50115@nat
            _exactHashes[0xd15c3715edec07f7UL] = "30_grabbing.ani"; // Feishu.exe#61225@48
            _exactHashes[0xd605f4d615b28c44UL] = "30_grabbing.ani"; // Feishu.exe#61225@32
            _exactHashes[0xf78d4b5211b18a70UL] = "30_grabbing.ani"; // WPS CURSOR_HandToolClick.cur@nat
            _exactHashes[0x0392d6b8204ab2b3UL] = "31_select_down.ani"; // kshell.dll#179@48
            _exactHashes[0x053b310b706ef613UL] = "31_select_down.ani"; // chrome.dll#50123@48
            _exactHashes[0x119107dce4c74295UL] = "31_select_down.ani"; // chrome.dll#50123@nat
            _exactHashes[0x42630a5a433d71d1UL] = "31_select_down.ani"; // msftedit.dll#120@nat
            _exactHashes[0x62c6228038104c46UL] = "31_select_down.ani"; // WPS CURSOR_MouseWheelBottom.cur@nat
            _exactHashes[0x68841253a58ea591UL] = "31_select_down.ani"; // chrome.dll#50123@64
            _exactHashes[0x6c6ed1e9532c1ae4UL] = "31_select_down.ani"; // kshell.dll#149@48
            _exactHashes[0xd765260a65b8b5bcUL] = "31_select_down.ani"; // WPS CURSOR_SelectTableCol.cur@nat
            _exactHashes[0xe092aeea27448c56UL] = "31_select_down.ani"; // WinScroll#32656
            _exactHashes[0xeabaa975b92b95eaUL] = "31_select_down.ani"; // kshell.dll#149@64
            _exactHashes[0x0b793487d271be6dUL] = "32_select_right.ani"; // chrome.dll#50116@48
            _exactHashes[0x1184f2e0ecde79d4UL] = "32_select_right.ani"; // kshell.dll#180@48
            _exactHashes[0x838dfd81861e8ecdUL] = "32_select_right.ani"; // chrome.dll#50116@nat
            _exactHashes[0x8e8d86bf10cd5370UL] = "32_select_right.ani"; // kshell.dll#180@64
            _exactHashes[0x9ed1c2249c4292acUL] = "32_select_right.ani"; // WPS CURSOR_MouseWheelR.cur@nat
            _exactHashes[0xa48ec32275cad854UL] = "32_select_right.ani"; // WPS CURSOR_SelectTableRow.cur@nat
            _exactHashes[0xb51faf742b963ca6UL] = "32_select_right.ani"; // WinScroll#32658
            _exactHashes[0xd10cd71614ff6c75UL] = "32_select_right.ani"; // msftedit.dll#115@nat
            _exactHashes[0xe61a103deacc2c3bUL] = "32_select_right.ani"; // chrome.dll#50116@64
            _exactHashes[0x094d3a0b4d9e62eeUL] = "33_hide_whitespace.ani"; // WPS CURSOR_HorHideWhiteSpace.cur@40
            _exactHashes[0x8ca59fad8edf6210UL] = "33_hide_whitespace.ani"; // WPS CURSOR_HideBlank.cur@nat
            _exactHashes[0x941fae34f9ff8655UL] = "33_hide_whitespace.ani"; // WPS CURSOR_HorHideWhiteSpace.cur@64
            _exactHashes[0xf90f569cdfe22346UL] = "33_hide_whitespace.ani"; // WPS CURSOR_HorHideWhiteSpace.cur@48
            _exactHashes[0x01e8809afcb22489UL] = "34_show_whitespace.ani"; // WPS CURSOR_HorShowWhiteSpace.cur@64
            _exactHashes[0x22821cebaf128734UL] = "34_show_whitespace.ani"; // WPS CURSOR_HorShowWhiteSpace.cur@40
            _exactHashes[0x8eb0b0d528dadc19UL] = "34_show_whitespace.ani"; // WPS CURSOR_DisplayPageBoundaries.cur@nat
            _exactHashes[0xa86f45ddac8df68bUL] = "34_show_whitespace.ani"; // WPS CURSOR_HorShowWhiteSpace.cur@48
            _exactHashes[0x041b469ffb552e97UL] = "35_select_left.ani"; // WPS CURSOR_SelTableRowYet.cur@nat
            _exactHashes[0x04409ca1a341400fUL] = "35_select_left.ani"; // WPS CURSOR_MouseWheelL.cur@nat
            _exactHashes[0x4dd03c3a7495aee6UL] = "35_select_left.ani"; // kshell.dll#182@48
            _exactHashes[0x524fda68c2b857cfUL] = "35_select_left.ani"; // chrome.dll#50126@64
            _exactHashes[0x5acbf172afc7b585UL] = "35_select_left.ani"; // chrome.dll#50126@48
            _exactHashes[0x6af6796dc0947127UL] = "35_select_left.ani"; // kshell.dll#182@64
            _exactHashes[0xc355e948f1537786UL] = "35_select_left.ani"; // msftedit.dll#122@nat
            _exactHashes[0xe2814c410d6c8625UL] = "35_select_left.ani"; // chrome.dll#50126@nat
            _exactHashes[0xf2ac2edf4ac909ccUL] = "35_select_left.ani"; // WinScroll#32657
            _exactHashes[0x2e6494435b086d5cUL] = "36_rotate.ani"; // WPS CURSOR_MoveToRotatePointandOption.cur@nat
            _exactHashes[0x355b7f5a603bb797UL] = "36_rotate.ani"; // kshell.dll#154@48
            _exactHashes[0x47d31bd6f6192f78UL] = "36_rotate.ani"; // kshell.dll#155@48
            _exactHashes[0x73e934c4855807d7UL] = "36_rotate.ani"; // WPS CURSOR_RotateShape.cur@nat
            _exactHashes[0x9464ca77d20f0be2UL] = "36_rotate.ani"; // WPS CURSOR_MoveToRotatePoint.cur@nat
            _exactHashes[0xc9d597c88d8d194bUL] = "36_rotate.ani"; // kshell.dll#154@64
            _exactHashes[0xfbc05bea76aa5211UL] = "36_rotate.ani"; // kshell.dll#155@64
            _exactHashes[0x02ba5911114bbf0eUL] = "37_eraser.ani"; // kshell.dll#189@48
            _exactHashes[0x39e452d38661f2a3UL] = "37_eraser.ani"; // kshell.dll#189@64
            _exactHashes[0x3c927526c6f5a322UL] = "37_eraser.ani"; // kshell.dll#212@48
            _exactHashes[0x667816db79b21f80UL] = "37_eraser.ani"; // WPS CURSOR_InkEraser.cur@nat
            _exactHashes[0xa102820df04de960UL] = "37_eraser.ani"; // WPS CURSOR_TableEraser.cur@nat
            _exactHashes[0xaec48097816263cbUL] = "37_eraser.ani"; // kshell.dll#212@nat
            _exactHashes[0xaf71bdf8bc0c2ae7UL] = "37_eraser.ani"; // WPS CURSOR_DeleteSplitLine.cur@nat
            _exactHashes[0xb57ae96c90470670UL] = "37_eraser.ani"; // WPS CURSOR_Eraser.cur@nat
            _exactHashes[0xf8ec841987ee2d57UL] = "37_eraser.ani"; // kshell.dll#212@32
            _exactHashes[0x34bba44321e5c28aUL] = "38_crop.ani"; // kshell.dll#197@64
            _exactHashes[0x4fb34a0ef8183148UL] = "38_crop.ani"; // WPS CURSOR_Clip.cur@nat
            _exactHashes[0xc05bc4f80e3efbeaUL] = "38_crop.ani"; // kshell.dll#197@48
            _exactHashes[0x419181685c0ddeadUL] = "39_hide_whitespace_h.ani"; // WPS CURSOR_VerHideWhiteSpace.cur@nat
            _exactHashes[0x61504ba2d6dd651fUL] = "39_hide_whitespace_h.ani"; // WPS CURSOR_VerHideWhiteSpace.cur@48
            _exactHashes[0x64d0b1a8ed5d6b08UL] = "39_hide_whitespace_h.ani"; // WPS CURSOR_VerHideWhiteSpace.cur@32
            _exactHashes[0xad5990b09dedda1fUL] = "39_hide_whitespace_h.ani"; // WPS CURSOR_VerHideWhiteSpace.cur@40
            _exactHashes[0x11e3db33b7d21255UL] = "40_show_whitespace_h.ani"; // WPS CURSOR_VerShowWhiteSpace.cur@32
            _exactHashes[0x230966768eca57d3UL] = "40_show_whitespace_h.ani"; // WPS CURSOR_VerShowWhiteSpace.cur@nat
            _exactHashes[0xabecd9189f3d67cfUL] = "40_show_whitespace_h.ani"; // WPS CURSOR_VerShowWhiteSpace.cur@40
        }

        public string MatchReplacement(IntPtr hCursor)
        {
            if (hCursor == IntPtr.Zero) return null;
            if (_systemHandles.Contains(hCursor)) return null;

            string cached;
            if (_handleCache.TryGetValue(hCursor, out cached))
                return cached;

            if (_handleCache.Count > 512) _handleCache.Clear();

            string matched = ClassifyCursor(hCursor);
            _handleCache[hCursor] = matched;
            return matched;
        }

        private string ClassifyCursor(IntPtr hCursor)
        {
            NativeWin32.ICONINFO ii;
            if (!NativeWin32.GetIconInfo(hCursor, out ii)) return null;

            int bw = 32, bh = 32;
            try
            {
                var bm = new NativeWin32.BITMAP();
                if (ii.hbmColor != IntPtr.Zero &&
                    NativeWin32.GetObject(ii.hbmColor, Marshal.SizeOf(typeof(NativeWin32.BITMAP)), ref bm) > 0)
                {
                    bw = Math.Max(1, bm.bmWidth);
                    bh = Math.Max(1, bm.bmHeight);
                }
                else if (ii.hbmMask != IntPtr.Zero &&
                         NativeWin32.GetObject(ii.hbmMask, Marshal.SizeOf(typeof(NativeWin32.BITMAP)), ref bm) > 0)
                {
                    bw = Math.Max(1, bm.bmWidth);
                    bh = Math.Max(1, bm.bmHeight / 2);
                }
            }
            finally
            {
                if (ii.hbmMask != IntPtr.Zero) NativeWin32.DeleteObject(ii.hbmMask);
                if (ii.hbmColor != IntPtr.Zero) NativeWin32.DeleteObject(ii.hbmColor);
            }

            int hx = (int)Math.Round(ii.xHotspot * 32.0 / bw);
            int hy = (int)Math.Round(ii.yHotspot * 32.0 / bh);

            // Render onto pure black and pure white 32x32 canvases
            Marshal.Copy(_zeros, 0, _dibBits, _zeros.Length);
            NativeWin32.DrawIconEx(_memDc, 0, 0, hCursor, 32, 32, 0, IntPtr.Zero, 3);
            Marshal.Copy(_dibBits, _bufBlack, 0, _bufBlack.Length);

            Marshal.Copy(_ones, 0, _dibBits, _ones.Length);
            NativeWin32.DrawIconEx(_memDc, 0, 0, hCursor, 32, 32, 0, IntPtr.Zero, 3);
            Marshal.Copy(_dibBits, _bufWhite, 0, _bufWhite.Length);

            ulong hash = 0xcbf29ce484222325UL;
            for (int i = 0; i < 1024; i++)
            {
                int bi = i * 4;
                int gb = (_bufBlack[bi] + _bufBlack[bi + 1] + _bufBlack[bi + 2]) / 3;
                int gw = (_bufWhite[bi] + _bufWhite[bi + 1] + _bufWhite[bi + 2]) / 3;
                byte code;
                if (gb == 0 && gw == 255) code = 0;
                else if (gb > 200 && gw < 55) code = 3;
                else
                {
                    int alpha = 255 - (gw - gb);
                    if (alpha < 64) code = 0;
                    else
                    {
                        int lum = (gb * 255) / Math.Max(1, alpha);
                        code = (lum < 128) ? (byte)1 : (byte)2;
                    }
                }
                _grid[i] = code;
                hash = (hash ^ code) * 0x100000001b3UL;
            }
            hash = (hash ^ (byte)(hx & 0xff)) * 0x100000001b3UL;
            hash = (hash ^ (byte)(hy & 0xff)) * 0x100000001b3UL;

            // Tier 1: Exact Hash Match (O(1))
            string exact;
            if (_exactHashes.TryGetValue(hash, out exact))
                return exact;

            // Tier 2: Universal Geometric Classifiers (covers Word, Excel, LibreOffice, Notion, Qt, etc.)
            if (IsRightPointingArrow(_grid, hx, hy))
                return "18_right_arrow.ani";

            string geomMatch = ClassifySymmetricGeometry(_grid, hx, hy);
            if (geomMatch != null)
                return geomMatch;

            return null;
        }

        private static int GridColSpan(byte[] grid, int x, int minY, int maxY)
        {
            if (x < 0 || x >= 32) return 0;
            int lo = 32, hi = -1;
            for (int y = minY; y <= maxY; y++)
            {
                byte v = grid[y * 32 + x];
                if (v == 1 || v == 2 || v == 3)
                {
                    if (y < lo) lo = y;
                    if (y > hi) hi = y;
                }
            }
            return hi >= lo ? (hi - lo + 1) : 0;
        }

        private static int GridRowSpan(byte[] grid, int y, int minX, int maxX)
        {
            if (y < 0 || y >= 32) return 0;
            int lo = 32, hi = -1;
            int row = y * 32;
            for (int x = minX; x <= maxX; x++)
            {
                byte v = grid[row + x];
                if (v == 1 || v == 2 || v == 3)
                {
                    if (x < lo) lo = x;
                    if (x > hi) hi = x;
                }
            }
            return hi >= lo ? (hi - lo + 1) : 0;
        }

        private static string ClassifySymmetricGeometry(byte[] grid, int hx, int hy)
        {
            int minX = 32, maxX = -1, minY = 32, maxY = -1, cnt = 0;
            for (int y = 0; y < 32; y++)
            {
                int row = y * 32;
                for (int x = 0; x < 32; x++)
                {
                    byte v = grid[row + x];
                    if (v == 1 || v == 2 || v == 3)
                    {
                        cnt++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            if (cnt < 18 || cnt > 360) return null;
            int w = maxX - minX + 1;
            int h = maxY - minY + 1;
            double cx = (minX + maxX) * 0.5;
            double cy = (minY + maxY) * 0.5;
            if (Math.Abs(hx - cx) > 4.0 || Math.Abs(hy - cy) > 4.0) return null;

            int hMatch = 0, vMatch = 0;
            for (int y = minY; y <= maxY; y++)
            {
                int row = y * 32;
                int my = maxY - (y - minY);
                for (int x = minX; x <= maxX; x++)
                {
                    byte v = grid[row + x];
                    if (v == 0) continue;
                    int mx = maxX - (x - minX);
                    bool hm = false;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int tx = mx + dx;
                        if (tx >= 0 && tx < 32 && grid[row + tx] != 0) { hm = true; break; }
                    }
                    if (hm) hMatch++;

                    bool vm = false;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        int ty = my + dy;
                        if (ty >= 0 && ty < 32 && grid[ty * 32 + x] != 0) { vm = true; break; }
                    }
                    if (vm) vMatch++;
                }
            }
            if ((double)hMatch / cnt < 0.85 || (double)vMatch / cnt < 0.85) return null;

            int lH = GridColSpan(grid, minX, minY, maxY);
            int rH = GridColSpan(grid, maxX, minY, maxY);
            int tW = GridRowSpan(grid, minY, minX, maxX);
            int bW = GridRowSpan(grid, maxY, minX, maxX);

            // 1. Horizontal I-Beam (├─┤) vs Horizontal Resize (↔)
            if (w >= 14 && h <= 10 && w >= h * 1.8)
            {
                int midH = GridColSpan(grid, (int)Math.Round(cx), minY, maxY);
                if (lH >= h - 2 && rH >= h - 2 && midH <= 3)
                    return "21_vertical_text.ani";
                if (lH <= 3 && rH <= 3 && GridColSpan(grid, minX + 3, minY, maxY) >= lH + 4)
                    return "10_horizontal.ani";
            }

            // 2. Vertical Resize (↕)
            if (h >= 14 && w <= 11 && h >= w * 1.8)
            {
                if (tW <= 3 && bW <= 3 && GridRowSpan(grid, minY + 3, minX, maxX) >= tW + 4)
                    return "09_vertical.ani";
            }

            // 3. Table Column Resize (←||→) & Table Row Resize (↑=↓)
            if (w >= 12 && w <= 26 && h >= 12 && h <= 26)
            {
                int lIn = Math.Max(GridColSpan(grid, minX + 2, minY, maxY), GridColSpan(grid, minX + 3, minY, maxY));
                int rIn = Math.Max(GridColSpan(grid, maxX - 2, minY, maxY), GridColSpan(grid, maxX - 3, minY, maxY));
                int tIn = Math.Max(GridRowSpan(grid, minY + 2, minX, maxX), GridRowSpan(grid, minY + 3, minX, maxX));
                int bIn = Math.Max(GridRowSpan(grid, maxY - 2, minX, maxX), GridRowSpan(grid, maxY - 3, minX, maxX));

                if (lH <= 3 && rH <= 3 && lIn >= lH + 4 && rIn >= rH + 4 && tIn <= tW + 1 && bIn <= bW + 1 && tW <= 7)
                    return "19_col_resize.ani";
                if (tW <= 3 && bW <= 3 && tIn >= tW + 4 && bIn >= bW + 4 && lIn <= lH + 1 && rIn <= rH + 1 && lH <= 7)
                    return "20_row_resize.ani";
            }

            return null;
        }

        private static bool IsRightPointingArrow(byte[] grid, int hx, int hy)
        {
            int minX = 32, maxX = -1, minY = 32, maxY = -1;
            int cntInk = 0, c1 = 0, c2 = 0;
            for (int y = 0; y < 32; y++)
            {
                int row = y * 32;
                for (int x = 0; x < 32; x++)
                {
                    byte v = grid[row + x];
                    if (v == 1 || v == 2)
                    {
                        cntInk++;
                        if (v == 1) c1++; else c2++;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (y < minY) minY = y;
                        if (y > maxY) maxY = y;
                    }
                }
            }
            if (cntInk < 60 || cntInk > 260) return false;
            int w = maxX - minX + 1;
            int h = maxY - minY + 1;
            if (w < 8 || w > 20 || h < 12 || h > 26) return false;

            // Hotspot must sit at the top-right apex of the silhouette
            if (hx < maxX - 3 || hy > minY + 3) return false;
            if (c1 < 25 || c2 < 25) return false;

            // Top 3 rows must be narrow and positioned at top-right
            int topMinX = 32, topMaxX = -1;
            for (int y = minY; y < Math.Min(minY + 3, 32); y++)
            {
                int row = y * 32;
                for (int x = 0; x < 32; x++)
                {
                    byte v = grid[row + x];
                    if (v == 1 || v == 2)
                    {
                        if (x < topMinX) topMinX = x;
                        if (x > topMaxX) topMaxX = x;
                    }
                }
            }
            if (topMaxX < 0 || (topMaxX - topMinX) > 5 || topMinX < maxX - 5) return false;

            // Middle rows (minY+6..minY+10) must widen substantially leftward
            int midMinX = 32, midMaxX = -1;
            for (int y = minY + 6; y < Math.Min(minY + 11, 32); y++)
            {
                int row = y * 32;
                for (int x = 0; x < 32; x++)
                {
                    byte v = grid[row + x];
                    if (v == 1 || v == 2)
                    {
                        if (x < midMinX) midMinX = x;
                        if (x > midMaxX) midMaxX = x;
                    }
                }
            }
            if (midMaxX < 0 || (midMaxX - midMinX) < 6 || midMinX > maxX - 6) return false;

            // Upper-left corner of bounding box must be empty (arrow points NE ↗, not NW ↖)
            int ulCnt = 0;
            for (int y = minY; y < Math.Min(minY + 4, 32); y++)
            {
                int row = y * 32;
                for (int x = minX; x < Math.Min(minX + 4, 32); x++)
                {
                    byte v = grid[row + x];
                    if (v == 1 || v == 2) ulCnt++;
                }
            }
            if (ulCnt > 1) return false;

            return true;
        }

        public void Dispose()
        {
            if (_memDc != IntPtr.Zero)
            {
                if (_oldBmp != IntPtr.Zero) NativeWin32.SelectObject(_memDc, _oldBmp);
                if (_dibBmp != IntPtr.Zero) NativeWin32.DeleteObject(_dibBmp);
                NativeWin32.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
                _dibBmp = IntPtr.Zero;
            }
        }
    }

    // =========================================================================
    // Ultra-Fast Dedicated Topmost Overlay Window for Extended Document Cursors
    // =========================================================================
    internal sealed class ExtendedCursorOverlayForm : Form
    {
        private bool _visibleOnScreen = false;
        private int _curSize = 32;
        private int _hotX = 0;
        private int _hotY = 0;
        private IntPtr _memDc;

        public ExtendedCursorOverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(-200, -200, 1, 1);
            TopMost = true;
            IntPtr screenDc = NativeWin32.GetDC(IntPtr.Zero);
            _memDc = NativeWin32.CreateCompatibleDC(screenDc);
            NativeWin32.ReleaseDC(IntPtr.Zero, screenDc);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeWin32.WS_EX_LAYERED | NativeWin32.WS_EX_TRANSPARENT |
                              NativeWin32.WS_EX_TOPMOST | NativeWin32.WS_EX_TOOLWINDOW |
                              NativeWin32.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public bool IsShowing { get { return _visibleOnScreen; } }

        public void ShowFrame(IntPtr hBitmap, int size, int hotX, int hotY, int cursorX, int cursorY)
        {
            if (hBitmap == IntPtr.Zero || IsDisposed) return;
            _curSize = size;
            _hotX = hotX;
            _hotY = hotY;

            if (!Visible) Show();

            IntPtr screenDc = NativeWin32.GetDC(IntPtr.Zero);
            IntPtr oldBmp = NativeWin32.SelectObject(_memDc, hBitmap);
            try
            {
                var sz = new NativeWin32.SIZE { cx = size, cy = size };
                var ptSrc = new NativeWin32.POINT { x = 0, y = 0 };
                var ptDst = new NativeWin32.POINT { x = cursorX - hotX, y = cursorY - hotY };
                var blend = new NativeWin32.BLENDFUNCTION
                {
                    BlendOp = NativeWin32.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = NativeWin32.AC_SRC_ALPHA
                };
                NativeWin32.UpdateLayeredWindow(
                    Handle, screenDc, ref ptDst, ref sz, _memDc, ref ptSrc, 0, ref blend, NativeWin32.ULW_ALPHA);
            }
            finally
            {
                NativeWin32.SelectObject(_memDc, oldBmp);
                NativeWin32.ReleaseDC(IntPtr.Zero, screenDc);
            }

            if (!_visibleOnScreen)
            {
                NativeWin32.SetWindowPos(
                    Handle, NativeWin32.HWND_TOPMOST,
                    cursorX - hotX, cursorY - hotY, size, size,
                    NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_SHOWWINDOW | NativeWin32.SWP_NOOWNERZORDER);
                _visibleOnScreen = true;
            }
        }

        public void MoveFast(int cursorX, int cursorY)
        {
            if (!_visibleOnScreen || IsDisposed) return;
            NativeWin32.SetWindowPos(
                Handle, NativeWin32.HWND_TOPMOST,
                cursorX - _hotX, cursorY - _hotY, 0, 0,
                NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_NOOWNERZORDER);
        }

        public void HideOverlay()
        {
            if (!_visibleOnScreen || IsDisposed) return;
            _visibleOnScreen = false;
            NativeWin32.SetWindowPos(
                Handle, IntPtr.Zero, -200, -200, 0, 0,
                NativeWin32.SWP_NOSIZE | NativeWin32.SWP_NOACTIVATE | NativeWin32.SWP_HIDEWINDOW);
        }

        protected override void Dispose(bool disposing)
        {
            if (_memDc != IntPtr.Zero)
            {
                NativeWin32.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
            }
            base.Dispose(disposing);
        }
    }

    // =========================================================================
    // Main Host Form: Trail Renderer + Extended Document Cursor Guard + Tray
    // =========================================================================
    public class LayeredTrailForm : Form
    {
        public const string WindowMarkerTitle = "MinimalCursorConcept3HostWindow";

        private const int HOTKEY_ID_TOGGLE_TRAIL = 9001;
        private const int HOTKEY_ID_STYLE = 9002;
        private const int HOTKEY_ID_TOGGLE_GUARD = 9003;

        // Trail state
        private readonly List<TrailNode> _nodes = new List<TrailNode>();
        private readonly System.Windows.Forms.Timer _timer;
        private readonly NotifyIcon _trayIcon;
        private readonly ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _miEnableTrail;
        private ToolStripMenuItem _miEnableGuard;
        private ToolStripMenuItem _miStyleBubble;
        private ToolStripMenuItem _miStyleRibbon;
        private ToolStripMenuItem _miStyleSparkle;
        private readonly List<ToolStripMenuItem> _themeItems = new List<ToolStripMenuItem>();

        private bool _trailEnabled = true;
        private bool _guardEnabled = true;
        private TrailStyle _style = TrailStyle.Bubble;
        private float _decaySpeed = 0.055f;
        private int _maxNodes = 22;
        private Point _lastCursorPos;
        private float _phase = 0.0f;
        private readonly Random _rng = new Random();

        // Extended Document Cursor Guard state
        private readonly AppCursorRecognizer _recognizer;
        private readonly ExtendedCursorOverlayForm _cursorOverlay;
        private readonly Dictionary<string, CursorSpriteSet> _spriteCache = new Dictionary<string, CursorSpriteSet>();
        private readonly bool _selfElevated;
        private bool _magInitialized = false;
        private static volatile bool _sysCursorHidden = false;
        private string _activeReplacementFile = null;
        private int _activeCursorSize = 32;
        private int _animTickCounter = 0;
        private int _animFrameIdx = 0;
        private IntPtr _lastElevatedCheckHwnd = IntPtr.Zero;
        private bool _lastElevatedCheckResult = false;
        private long _lastElevatedCheckMs = 0;

        // Low-level mouse hook & WinEvent cursor hook (pure user-space, zero DLL injection)
        private IntPtr _mouseHook = IntPtr.Zero;
        private NativeWin32.LowLevelMouseProc _mouseHookDelegate;
        private IntPtr _winEventHook = IntPtr.Zero;
        private NativeWin32.WinEventDelegate _winEventDelegate;

        private readonly List<TrailTheme> _themes = new List<TrailTheme>
        {
            new TrailTheme("Concept-Mint",   "Mint · 薄荷流光",   Color.FromArgb(212, 244, 145), Color.FromArgb(176, 238, 198), Color.FromArgb(30, 34, 44),   Color.FromArgb(255, 255, 255)),
            new TrailTheme("Concept-Yogurt", "Yogurt · 冰川青蓝", Color.FromArgb(190, 232, 255), Color.FromArgb(168, 208, 255), Color.FromArgb(30, 34, 44),   Color.FromArgb(255, 255, 255)),
            new TrailTheme("Concept-Dark",   "Dark · 曜石暗夜",   Color.FromArgb(22, 26, 34),    Color.FromArgb(46, 62, 88),    Color.FromArgb(252, 254, 255), Color.FromArgb(24, 28, 36)),
            new TrailTheme("Concept-Light",  "Light · 纯净云白",  Color.FromArgb(255, 255, 255), Color.FromArgb(225, 241, 255), Color.FromArgb(30, 34, 44),   Color.FromArgb(255, 255, 255))
        };
        private TrailTheme _activeTheme;

        public static void SafeRestoreSystemCursorStatic()
        {
            try
            {
                if (_sysCursorHidden)
                {
                    NativeWin32.MagShowSystemCursor(true);
                    _sysCursorHidden = false;
                }
            }
            catch { }
        }

        public static void ForceEnsureSystemCursorVisibleOnStartupOrStop()
        {
            try
            {
                if (NativeWin32.MagInitialize())
                {
                    NativeWin32.MagShowSystemCursor(true);
                    NativeWin32.MagUninitialize();
                }
            }
            catch { }
            _sysCursorHidden = false;
        }

        public static void EnsureRegistryAnimatedNormalAndRefresh()
        {
            string personPath = null;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors", true))
                {
                    if (key != null)
                    {
                        object arrowVal = key.GetValue("Arrow");
                        if (arrowVal != null)
                        {
                            string arrowStr = arrowVal.ToString();
                            if (arrowStr.IndexOf("01_normal_static.cur", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                string fixedPath = arrowStr.Replace("01_normal_static.cur", "01_normal.ani");
                                key.SetValue("Arrow", fixedPath, RegistryValueKind.ExpandString);
                            }
                            else if (arrowStr.IndexOf("01_normal.cur", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                string aniCandidate = arrowStr.Replace("01_normal.cur", "01_normal.ani");
                                if (File.Exists(Environment.ExpandEnvironmentVariables(aniCandidate)))
                                {
                                    key.SetValue("Arrow", aniCandidate, RegistryValueKind.ExpandString);
                                }
                            }
                        }

                        object personVal = key.GetValue("Person");
                        if (personVal != null)
                        {
                            string expanded = Environment.ExpandEnvironmentVariables(personVal.ToString());
                            if (!string.IsNullOrEmpty(expanded) && File.Exists(expanded))
                                personPath = expanded;
                        }
                    }
                }
            }
            catch { }

            // Ensure Windows legacy GDI mouse trails (which break .ani animation & DPI scaling) are disabled
            NativeWin32.SystemParametersInfo(NativeWin32.SPI_SETMOUSETRAILS, 0, IntPtr.Zero, 0x03);

            // Reload all system cursors from registry
            NativeWin32.SystemParametersInfo(NativeWin32.SPI_SETCURSORS, 0, IntPtr.Zero, 0x03);

            // Fix Windows 11 SPI_SETCURSORS bug where OCR_PERSON (32672) is ignored on reload
            if (!string.IsNullOrEmpty(personPath))
            {
                try
                {
                    IntPtr hPerson = NativeWin32.LoadImage(
                        IntPtr.Zero, personPath, NativeWin32.IMAGE_CURSOR, 0, 0,
                        NativeWin32.LR_LOADFROMFILE | NativeWin32.LR_DEFAULTSIZE);
                    if (hPerson != IntPtr.Zero)
                    {
                        NativeWin32.SetSystemCursor(hPerson, NativeWin32.OCR_PERSON);
                    }
                }
                catch { }
            }
        }

        public LayeredTrailForm(string initialTheme, string initialStyle, bool startWithTrail, bool startWithGuard)
        {
            Text = WindowMarkerTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = new Rectangle(0, 0, 1, 1);
            TopMost = true;

            _trailEnabled = startWithTrail;
            _guardEnabled = startWithGuard;
            _selfElevated = NativeWin32.IsCurrentProcessElevated();
            _activeTheme = _themes[0];
            DetectActiveThemeFromRegistry(initialTheme);

            if (!string.IsNullOrEmpty(initialStyle))
            {
                if (initialStyle.Equals("ribbon", StringComparison.OrdinalIgnoreCase)) _style = TrailStyle.Ribbon;
                else if (initialStyle.Equals("sparkle", StringComparison.OrdinalIgnoreCase)) _style = TrailStyle.Sparkle;
            }

            _recognizer = new AppCursorRecognizer();
            _cursorOverlay = new ExtendedCursorOverlayForm();

            try
            {
                _magInitialized = NativeWin32.MagInitialize();
                if (_magInitialized)
                {
                    NativeWin32.MagShowSystemCursor(true);
                    _sysCursorHidden = false;
                }
            }
            catch { _magInitialized = false; }

            _trayMenu = BuildTrayMenu();
            _trayIcon = new NotifyIcon
            {
                Icon = CreateTrayIcon(_activeTheme),
                Text = "Concept 3 指针助手 · Alt+E 扩展覆盖 / Alt+T 拖尾",
                ContextMenuStrip = _trayMenu,
                Visible = true
            };
            _trayIcon.MouseClick += (s, e) =>
            {
                if (e.Button == MouseButtons.Left) ToggleGuardEnabled();
            };

            _lastCursorPos = Cursor.Position;

            // Install pure user-space low-level mouse hook (zero-lag overlay tracking)
            _mouseHookDelegate = MouseHookCallback;
            _mouseHook = NativeWin32.SetWindowsHookEx(NativeWin32.WH_MOUSE_LL, _mouseHookDelegate, IntPtr.Zero, 0);

            // Install out-of-context WinEvent hook for instant cursor-shape change detection
            _winEventDelegate = WinEventCallback;
            _winEventHook = NativeWin32.SetWinEventHook(
                NativeWin32.EVENT_OBJECT_SHOW, NativeWin32.EVENT_OBJECT_NAMECHANGE,
                IntPtr.Zero, _winEventDelegate, 0, 0,
                NativeWin32.WINEVENT_OUTOFCONTEXT | NativeWin32.WINEVENT_SKIPOWNPROCESS);

            _timer = new System.Windows.Forms.Timer { Interval = 14 }; // ~70 FPS
            _timer.Tick += OnTick;
            _timer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= NativeWin32.WS_EX_LAYERED | NativeWin32.WS_EX_TRANSPARENT |
                              NativeWin32.WS_EX_TOPMOST | NativeWin32.WS_EX_TOOLWINDOW |
                              NativeWin32.WS_EX_NOACTIVATE;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            NativeWin32.RegisterHotKey(Handle, HOTKEY_ID_TOGGLE_TRAIL, NativeWin32.MOD_ALT, (uint)Keys.T);
            NativeWin32.RegisterHotKey(Handle, HOTKEY_ID_STYLE, NativeWin32.MOD_ALT, (uint)Keys.Y);
            NativeWin32.RegisterHotKey(Handle, HOTKEY_ID_TOGGLE_GUARD, NativeWin32.MOD_ALT, (uint)Keys.E);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _timer.Stop();
            DeactivateExtendedCursor();
            if (_magInitialized)
            {
                try { NativeWin32.MagShowSystemCursor(true); NativeWin32.MagUninitialize(); } catch { }
                _magInitialized = false;
                _sysCursorHidden = false;
            }
            if (_mouseHook != IntPtr.Zero)
            {
                NativeWin32.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            if (_winEventHook != IntPtr.Zero)
            {
                NativeWin32.UnhookWinEvent(_winEventHook);
                _winEventHook = IntPtr.Zero;
            }
            NativeWin32.UnregisterHotKey(Handle, HOTKEY_ID_TOGGLE_TRAIL);
            NativeWin32.UnregisterHotKey(Handle, HOTKEY_ID_STYLE);
            NativeWin32.UnregisterHotKey(Handle, HOTKEY_ID_TOGGLE_GUARD);

            ClearSpriteCache();
            if (_cursorOverlay != null && !_cursorOverlay.IsDisposed) _cursorOverlay.Dispose();
            if (_recognizer != null) _recognizer.Dispose();
            if (_trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            base.OnFormClosing(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == NativeWin32.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HOTKEY_ID_TOGGLE_TRAIL) ToggleTrailEnabled();
                else if (id == HOTKEY_ID_STYLE) CycleStyle();
                else if (id == HOTKEY_ID_TOGGLE_GUARD) ToggleGuardEnabled();
            }
            else if (m.Msg == NativeWin32.WM_APP_TOGGLE_TRAIL)
            {
                ToggleTrailEnabled();
                return;
            }
            else if (m.Msg == NativeWin32.WM_APP_TOGGLE_GUARD)
            {
                ToggleGuardEnabled();
                return;
            }
            base.WndProc(ref m);
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && wParam.ToInt32() == NativeWin32.WM_MOUSEMOVE)
            {
                if (_guardEnabled && _activeReplacementFile != null && _cursorOverlay.IsShowing)
                {
                    var hs = (NativeWin32.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(NativeWin32.MSLLHOOKSTRUCT));
                    _cursorOverlay.MoveFast(hs.pt.x, hs.pt.y);
                }
            }
            return NativeWin32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private void WinEventCallback(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            if (idObject == NativeWin32.OBJID_CURSOR && _guardEnabled)
            {
                EvaluateExtendedCursorState(false);
            }
        }

        private void ClearSpriteCache()
        {
            foreach (var kv in _spriteCache)
            {
                if (kv.Value != null) kv.Value.Dispose();
            }
            _spriteCache.Clear();
        }

        private string ResolveThemeFolder(string themeId)
        {
            string localApp = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Cursors", themeId);
            if (Directory.Exists(localApp)) return localApp;

            string exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            string localRepo = Path.Combine(exeDir, themeId);
            if (Directory.Exists(localRepo)) return localRepo;
            return localApp;
        }

        private int ComputeTargetCursorPixelSize(NativeWin32.POINT pt)
        {
            int baseSize = 32;
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors"))
                {
                    if (key != null)
                    {
                        object v = key.GetValue("CursorBaseSize");
                        if (v is int) baseSize = Math.Max(32, (int)v);
                    }
                }
            }
            catch { }

            uint dpiX = 96, dpiY = 96;
            try
            {
                IntPtr hMon = NativeWin32.MonitorFromPoint(pt, NativeWin32.MONITOR_DEFAULTTONEAREST);
                if (hMon != IntPtr.Zero)
                {
                    if (NativeWin32.GetDpiForMonitor(hMon, NativeWin32.MDT_EFFECTIVE_DPI, out dpiX, out dpiY) != 0)
                        dpiX = 96;
                }
            }
            catch { dpiX = 96; }

            int desired = (int)Math.Round(baseSize * (dpiX / 96.0));
            int[] supported = { 32, 40, 48, 64 };
            int best = 32;
            int bestDiff = int.MaxValue;
            foreach (int s in supported)
            {
                int d = Math.Abs(s - desired);
                if (d < bestDiff) { bestDiff = d; best = s; }
            }
            return best;
        }

        private CursorSpriteSet GetSpriteSet(string filename, int size)
        {
            string key = _activeTheme.Id + "|" + size + "|" + filename;
            CursorSpriteSet set;
            if (_spriteCache.TryGetValue(key, out set)) return set;

            string dir = ResolveThemeFolder(_activeTheme.Id);
            string fullPath = Path.Combine(dir, filename);
            if (!File.Exists(fullPath))
            {
                string curFallback = Path.Combine(dir, filename.Replace(".ani", ".cur"));
                if (File.Exists(curFallback)) fullPath = curFallback;
            }

            set = AniSpriteLoader.Load(fullPath, size);
            _spriteCache[key] = set;
            return set;
        }

        private bool IsUnderElevatedWindow(NativeWin32.POINT pt)
        {
            if (_selfElevated) return false;
            IntPtr hwnd = NativeWin32.WindowFromPoint(pt);
            long now = Environment.TickCount;
            if (hwnd == _lastElevatedCheckHwnd && Math.Abs(now - _lastElevatedCheckMs) < 300)
                return _lastElevatedCheckResult;

            bool elevated = NativeWin32.IsWindowElevated(hwnd);
            _lastElevatedCheckHwnd = hwnd;
            _lastElevatedCheckResult = elevated;
            _lastElevatedCheckMs = now;
            return elevated;
        }

        private void ActivateExtendedCursor(string replacementFile, NativeWin32.POINT pt, bool advanceFrame)
        {
            if (!_magInitialized) return;
            if (IsUnderElevatedWindow(pt))
            {
                DeactivateExtendedCursor();
                return;
            }

            int sz = ComputeTargetCursorPixelSize(pt);
            CursorSpriteSet sprite = GetSpriteSet(replacementFile, sz);
            if (sprite == null || sprite.HBitmaps == null || sprite.HBitmaps.Length == 0)
            {
                DeactivateExtendedCursor();
                return;
            }

            bool shapeChanged = (replacementFile != _activeReplacementFile || sz != _activeCursorSize);
            if (shapeChanged)
            {
                _activeReplacementFile = replacementFile;
                _activeCursorSize = sz;
                _animFrameIdx = 0;
                _animTickCounter = 0;
            }
            else if (advanceFrame)
            {
                _animTickCounter++;
                // 3 jiffies (~50ms) per frame matches our 16-frame .ani timing (~3.5 ticks at 14ms)
                if (_animTickCounter >= 4)
                {
                    _animTickCounter = 0;
                    _animFrameIdx = (_animFrameIdx + 1) % sprite.HBitmaps.Length;
                }
                else
                {
                    _cursorOverlay.MoveFast(pt.x, pt.y);
                    return;
                }
            }

            // ZERO-GAP ORDER: Show our overlay BEFORE hiding the native cursor!
            IntPtr hbmp = sprite.HBitmaps[_animFrameIdx % sprite.HBitmaps.Length];
            _cursorOverlay.ShowFrame(hbmp, sprite.Size, sprite.HotX, sprite.HotY, pt.x, pt.y);

            if (!_sysCursorHidden)
            {
                if (NativeWin32.MagShowSystemCursor(false))
                    _sysCursorHidden = true;
            }
        }

        private void DeactivateExtendedCursor()
        {
            // ZERO-GAP ORDER: Restore the native cursor BEFORE hiding our overlay!
            if (_sysCursorHidden)
            {
                try { NativeWin32.MagShowSystemCursor(true); } catch { }
                _sysCursorHidden = false;
            }
            if (_cursorOverlay != null && _cursorOverlay.IsShowing)
            {
                _cursorOverlay.HideOverlay();
            }
            _activeReplacementFile = null;
        }

        private void EvaluateExtendedCursorState(bool advanceFrame)
        {
            if (!_guardEnabled || !_magInitialized)
            {
                if (_activeReplacementFile != null || _sysCursorHidden)
                    DeactivateExtendedCursor();
                return;
            }

            var ci = new NativeWin32.CURSORINFO { cbSize = Marshal.SizeOf(typeof(NativeWin32.CURSORINFO)) };
            if (!NativeWin32.GetCursorInfo(ref ci))
            {
                DeactivateExtendedCursor();
                return;
            }

            // If Windows/app intentionally hid the cursor (e.g. while typing), restore & hide overlay
            if ((ci.flags & NativeWin32.CURSOR_SHOWING) == 0 || ci.hCursor == IntPtr.Zero)
            {
                DeactivateExtendedCursor();
                return;
            }

            string replacement = _recognizer.MatchReplacement(ci.hCursor);
            if (replacement != null)
            {
                ActivateExtendedCursor(replacement, ci.ptScreenPos, advanceFrame);
            }
            else
            {
                if (_activeReplacementFile != null || _sysCursorHidden)
                    DeactivateExtendedCursor();
            }
        }

        private void DetectActiveThemeFromRegistry(string overrideTheme)
        {
            string target = overrideTheme;
            if (string.IsNullOrEmpty(target))
            {
                try
                {
                    using (RegistryKey key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors"))
                    {
                        if (key != null)
                        {
                            object val = key.GetValue(null);
                            if (val != null) target = val.ToString();
                        }
                    }
                }
                catch { }
            }
            if (!string.IsNullOrEmpty(target))
            {
                foreach (var t in _themes)
                {
                    if (target.IndexOf(t.Id, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        _activeTheme = t;
                        break;
                    }
                }
            }
        }

        private Icon CreateTrayIcon(TrailTheme theme)
        {
            using (Bitmap bmp = new Bitmap(32, 32, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                using (Pen haloPen = new Pen(theme.Halo, 4.5f) { LineJoin = LineJoin.Round })
                using (Pen strokePen = new Pen(theme.Stroke, 2.2f) { LineJoin = LineJoin.Round })
                using (Brush fillBrush = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), theme.Fill1, theme.Fill2, 45f))
                {
                    g.DrawEllipse(haloPen, 16, 16, 10, 10);
                    g.DrawEllipse(strokePen, 16, 16, 10, 10);
                    g.FillEllipse(fillBrush, 16, 16, 10, 10);

                    PointF[] tri = { new PointF(5, 4), new PointF(5, 22), new PointF(21, 13) };
                    g.DrawPolygon(haloPen, tri);
                    g.DrawPolygon(strokePen, tri);
                    g.FillPolygon(fillBrush, tri);
                }
                return Icon.FromHandle(bmp.GetHicon());
            }
        }

        private ContextMenuStrip BuildTrayMenu()
        {
            var menu = new ContextMenuStrip();

            _miEnableGuard = new ToolStripMenuItem("启用文档/应用扩展指针覆盖 · 右上指向等 (Alt+E)", null, (s, e) => ToggleGuardEnabled())
            {
                Checked = _guardEnabled,
                Font = new Font(SystemFonts.MenuFont, FontStyle.Bold)
            };
            menu.Items.Add(_miEnableGuard);

            _miEnableTrail = new ToolStripMenuItem("启用极简流光粒子拖尾 (Alt+T)", null, (s, e) => ToggleTrailEnabled())
            {
                Checked = _trailEnabled
            };
            menu.Items.Add(_miEnableTrail);
            menu.Items.Add(new ToolStripSeparator());

            var styleHeader = new ToolStripMenuItem("拖尾样式 (Alt+Y 切换)");
            _miStyleBubble = new ToolStripMenuItem("● 圆润珠链 (Concept 3 推荐)", null, (s, e) => SetStyle(TrailStyle.Bubble));
            _miStyleRibbon = new ToolStripMenuItem("〰 流光丝带 (Fluid Ribbon)", null, (s, e) => SetStyle(TrailStyle.Ribbon));
            _miStyleSparkle = new ToolStripMenuItem("✦ 星尘微粒 (Sparkle Dust)", null, (s, e) => SetStyle(TrailStyle.Sparkle));
            styleHeader.DropDownItems.AddRange(new ToolStripItem[] { _miStyleBubble, _miStyleRibbon, _miStyleSparkle });
            menu.Items.Add(styleHeader);

            var themeHeader = new ToolStripMenuItem("配色主题");
            foreach (var t in _themes)
            {
                var captured = t;
                var item = new ToolStripMenuItem(t.Name, null, (s, e) => SetTheme(captured));
                _themeItems.Add(item);
                themeHeader.DropDownItems.Add(item);
            }
            menu.Items.Add(themeHeader);

            var lenHeader = new ToolStripMenuItem("拖尾长度");
            lenHeader.DropDownItems.Add(new ToolStripMenuItem("短促灵动 (Short)", null, (s, e) => { _decaySpeed = 0.085f; _maxNodes = 14; }));
            lenHeader.DropDownItems.Add(new ToolStripMenuItem("标准流光 (Medium)", null, (s, e) => { _decaySpeed = 0.055f; _maxNodes = 22; }));
            lenHeader.DropDownItems.Add(new ToolStripMenuItem("悠长丝滑 (Long)", null, (s, e) => { _decaySpeed = 0.035f; _maxNodes = 34; }));
            menu.Items.Add(lenHeader);

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("刷新系统动态指针 (修复尺寸/动效)", null, (s, e) =>
            {
                DeactivateExtendedCursor();
                EnsureRegistryAnimatedNormalAndRefresh();
                _recognizer.RefreshSystemCursorHandles();
            }));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("退出指针助手 (Exit)", null, (s, e) => Application.Exit()));

            UpdateMenuChecks();
            return menu;
        }

        private void UpdateMenuChecks()
        {
            if (_miEnableGuard != null) _miEnableGuard.Checked = _guardEnabled;
            if (_miEnableTrail != null) _miEnableTrail.Checked = _trailEnabled;
            if (_miStyleBubble != null) _miStyleBubble.Checked = (_style == TrailStyle.Bubble);
            if (_miStyleRibbon != null) _miStyleRibbon.Checked = (_style == TrailStyle.Ribbon);
            if (_miStyleSparkle != null) _miStyleSparkle.Checked = (_style == TrailStyle.Sparkle);

            for (int i = 0; i < _themes.Count && i < _themeItems.Count; i++)
            {
                _themeItems[i].Checked = (_themes[i].Id == _activeTheme.Id);
            }
        }

        public void ToggleGuardEnabled()
        {
            _guardEnabled = !_guardEnabled;
            if (!_guardEnabled)
            {
                DeactivateExtendedCursor();
            }
            UpdateMenuChecks();
            _trayIcon.ShowBalloonTip(900, "文档扩展指针覆盖",
                _guardEnabled ? "已开启文档/应用扩展指针覆盖（WPS/Word 右上指向、分栏、格式刷等）" : "已暂停扩展指针覆盖",
                ToolTipIcon.Info);
        }

        public void ToggleTrailEnabled()
        {
            _trailEnabled = !_trailEnabled;
            if (!_trailEnabled)
            {
                _nodes.Clear();
                ClearLayeredWindow();
            }
            UpdateMenuChecks();
            _trayIcon.ShowBalloonTip(900, "极简流光拖尾",
                _trailEnabled ? "已开启鼠标粒子拖尾特效 (Alt+T 可随时关闭)" : "已暂停粒子拖尾特效",
                ToolTipIcon.Info);
        }

        private void SetStyle(TrailStyle style)
        {
            _style = style;
            UpdateMenuChecks();
        }

        private void CycleStyle()
        {
            _style = (TrailStyle)(((int)_style + 1) % 3);
            UpdateMenuChecks();
        }

        private void SetTheme(TrailTheme theme)
        {
            _activeTheme = theme;
            ClearSpriteCache();
            _trayIcon.Icon = CreateTrayIcon(theme);
            UpdateMenuChecks();
        }

        private void OnTick(object sender, EventArgs e)
        {
            // 1. Extended Document / App Cursor Guard tick (updates animation frames & catches missed WinEvents)
            EvaluateExtendedCursorState(true);

            // 2. Particle Trail tick
            if (!_trailEnabled) return;

            _phase = (_phase + 0.04f) % (float)(Math.PI * 2.0);
            Point cur = Cursor.Position;
            float dx = cur.X - _lastCursorPos.X;
            float dy = cur.Y - _lastCursorPos.Y;
            float dist = (float)Math.Sqrt(dx * dx + dy * dy);

            if (dist >= 2.5f)
            {
                int steps = Math.Min((int)(dist / 6.0f) + 1, 4);
                for (int s = 1; s <= steps; s++)
                {
                    float t = (float)s / steps;
                    float nx = _lastCursorPos.X + 6.0f + dx * t;
                    float ny = _lastCursorPos.Y + 6.0f + dy * t;
                    _nodes.Insert(0, new TrailNode
                    {
                        X = nx,
                        Y = ny,
                        Age = (1.0f - t) * _decaySpeed * 0.5f,
                        DriftX = (float)(_rng.NextDouble() - 0.5) * 0.9f,
                        DriftY = (float)(_rng.NextDouble() - 0.5) * 0.9f
                    });
                }
                while (_nodes.Count > _maxNodes)
                {
                    _nodes.RemoveAt(_nodes.Count - 1);
                }
                _lastCursorPos = cur;
            }

            if (_nodes.Count == 0) return;

            for (int i = _nodes.Count - 1; i >= 0; i--)
            {
                TrailNode n = _nodes[i];
                n.Age += _decaySpeed;
                if (_style == TrailStyle.Sparkle)
                {
                    n.X += n.DriftX;
                    n.Y += n.DriftY;
                }
                if (n.Age >= 1.0f)
                {
                    _nodes.RemoveAt(i);
                }
                else
                {
                    _nodes[i] = n;
                }
            }

            if (_nodes.Count == 0)
            {
                ClearLayeredWindow();
                return;
            }

            RenderTrailToLayeredWindow();
        }

        private void ClearLayeredWindow()
        {
            using (Bitmap bmp = new Bitmap(1, 1, PixelFormat.Format32bppPArgb))
            {
                ApplyBitmapToLayeredWindow(bmp, 0, 0);
            }
        }

        private Color LerpColor(Color a, Color b, float t, int alpha)
        {
            t = Math.Max(0f, Math.Min(1f, t));
            alpha = Math.Max(0, Math.Min(255, alpha));
            int r = (int)(a.R + (b.R - a.R) * t);
            int g = (int)(a.G + (b.G - a.G) * t);
            int bl = (int)(a.B + (b.B - a.B) * t);
            return Color.FromArgb(alpha, r, g, bl);
        }

        private void RenderTrailToLayeredWindow()
        {
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < _nodes.Count; i++)
            {
                var n = _nodes[i];
                if (n.X < minX) minX = n.X;
                if (n.Y < minY) minY = n.Y;
                if (n.X > maxX) maxX = n.X;
                if (n.Y > maxY) maxY = n.Y;
            }

            int pad = 20;
            int winX = (int)Math.Floor(minX) - pad;
            int winY = (int)Math.Floor(minY) - pad;
            int winW = Math.Max(16, (int)Math.Ceiling(maxX - minX) + pad * 2);
            int winH = Math.Max(16, (int)Math.Ceiling(maxY - minY) + pad * 2);

            using (Bitmap bmp = new Bitmap(winW, winH, PixelFormat.Format32bppPArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);

                if (_style == TrailStyle.Bubble)
                {
                    for (int i = _nodes.Count - 1; i >= 1; i -= 2)
                    {
                        var n = _nodes[i];
                        float life = 1.0f - n.Age;
                        float r = 1.6f + 4.6f * life;
                        int alpha = (int)(225 * life * life);
                        if (alpha < 10) continue;

                        float lx = n.X - winX;
                        float ly = n.Y - winY;
                        float wave = 0.5f + 0.5f * (float)Math.Sin(_phase + i * 0.4f);

                        Color fillCol = LerpColor(_activeTheme.Fill1, _activeTheme.Fill2, wave, alpha);
                        Color strokeCol = Color.FromArgb(alpha, _activeTheme.Stroke);

                        RectangleF rect = new RectangleF(lx - r, ly - r, r * 2f, r * 2f);
                        using (Pen strokePen = new Pen(strokeCol, 1.5f))
                        using (SolidBrush fillBrush = new SolidBrush(fillCol))
                        {
                            g.FillEllipse(fillBrush, rect);
                            g.DrawEllipse(strokePen, rect);
                        }
                    }
                }
                else if (_style == TrailStyle.Ribbon && _nodes.Count >= 2)
                {
                    for (int i = _nodes.Count - 1; i >= 1; i--)
                    {
                        var n0 = _nodes[i];
                        var n1 = _nodes[i - 1];
                        float life = 1.0f - n0.Age;
                        float width = Math.Max(1.2f, 7.5f * life);
                        int alpha = (int)(215 * life);
                        if (alpha < 10) continue;

                        float wave = 0.5f + 0.5f * (float)Math.Sin(_phase + i * 0.35f);
                        Color fillCol = LerpColor(_activeTheme.Fill1, _activeTheme.Fill2, wave, alpha);
                        Color strokeCol = Color.FromArgb((int)(alpha * 0.9f), _activeTheme.Stroke);

                        PointF p0 = new PointF(n0.X - winX, n0.Y - winY);
                        PointF p1 = new PointF(n1.X - winX, n1.Y - winY);

                        using (Pen outerPen = new Pen(strokeCol, width + 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        using (Pen innerPen = new Pen(fillCol, width) { StartCap = LineCap.Round, EndCap = LineCap.Round })
                        {
                            g.DrawLine(outerPen, p0, p1);
                            g.DrawLine(innerPen, p0, p1);
                        }
                    }
                }
                else if (_style == TrailStyle.Sparkle)
                {
                    for (int i = _nodes.Count - 1; i >= 0; i--)
                    {
                        var n = _nodes[i];
                        float life = 1.0f - n.Age;
                        float r = 1.5f + 4.8f * life;
                        int alpha = (int)(235 * life);
                        if (alpha < 12) continue;

                        float lx = n.X - winX;
                        float ly = n.Y - winY;
                        float wave = 0.5f + 0.5f * (float)Math.Sin(_phase + i * 0.5f);
                        Color fillCol = LerpColor(_activeTheme.Fill1, _activeTheme.Fill2, wave, alpha);
                        Color strokeCol = Color.FromArgb((int)(alpha * 0.85f), _activeTheme.Stroke);

                        float ir = r * 0.36f;
                        PointF[] star =
                        {
                            new PointF(lx, ly - r),
                            new PointF(lx + ir, ly - ir),
                            new PointF(lx + r, ly),
                            new PointF(lx + ir, ly + ir),
                            new PointF(lx, ly + r),
                            new PointF(lx - ir, ly + ir),
                            new PointF(lx - r, ly),
                            new PointF(lx - ir, ly - ir)
                        };
                        using (Pen strokePen = new Pen(strokeCol, 1.4f) { LineJoin = LineJoin.Round })
                        using (SolidBrush fillBrush = new SolidBrush(fillCol))
                        {
                            g.FillPolygon(fillBrush, star);
                            g.DrawPolygon(strokePen, star);
                        }
                    }
                }

                ApplyBitmapToLayeredWindow(bmp, winX, winY);
            }
        }

        private void ApplyBitmapToLayeredWindow(Bitmap bmp, int x, int y)
        {
            IntPtr screenDc = NativeWin32.GetDC(IntPtr.Zero);
            IntPtr memDc = NativeWin32.CreateCompatibleDC(screenDc);
            IntPtr hBitmap = IntPtr.Zero;
            IntPtr oldBitmap = IntPtr.Zero;

            try
            {
                hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
                oldBitmap = NativeWin32.SelectObject(memDc, hBitmap);

                var size = new NativeWin32.SIZE { cx = bmp.Width, cy = bmp.Height };
                var pointSource = new NativeWin32.POINT { x = 0, y = 0 };
                var topPos = new NativeWin32.POINT { x = x, y = y };
                var blend = new NativeWin32.BLENDFUNCTION
                {
                    BlendOp = NativeWin32.AC_SRC_OVER,
                    BlendFlags = 0,
                    SourceConstantAlpha = 255,
                    AlphaFormat = NativeWin32.AC_SRC_ALPHA
                };

                NativeWin32.UpdateLayeredWindow(Handle, screenDc, ref topPos, ref size, memDc, ref pointSource, 0, ref blend, NativeWin32.ULW_ALPHA);
            }
            finally
            {
                NativeWin32.ReleaseDC(IntPtr.Zero, screenDc);
                if (hBitmap != IntPtr.Zero)
                {
                    NativeWin32.SelectObject(memDc, oldBitmap);
                    NativeWin32.DeleteObject(hBitmap);
                }
                NativeWin32.DeleteDC(memDc);
            }
        }
    }

    internal static class Program
    {
        private const string MutexName = "Global\\MinimalCursorConcept3TrailMutex";

        private static bool StopExistingGracefully()
        {
            bool foundAny = false;
            IntPtr existingHwnd = NativeWin32.FindWindow(null, LayeredTrailForm.WindowMarkerTitle);
            if (existingHwnd != IntPtr.Zero)
            {
                NativeWin32.PostMessage(existingHwnd, NativeWin32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                foundAny = true;
            }

            var currentProc = Process.GetCurrentProcess();
            var existing = Process.GetProcessesByName(currentProc.ProcessName);
            foreach (var p in existing)
            {
                if (p.Id != currentProc.Id)
                {
                    foundAny = true;
                    try
                    {
                        if (!p.WaitForExit(450))
                            p.Kill();
                    }
                    catch { }
                }
            }
            return foundAny;
        }

        [STAThread]
        private static void Main(string[] args)
        {
            // Declare Per-Monitor DPI v2 Awareness so cursor pixel size & coordinates match Windows 1:1
            try
            {
                if (!NativeWin32.SetProcessDpiAwarenessContext(NativeWin32.DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
                    NativeWin32.SetProcessDPIAware();
            }
            catch
            {
                try { NativeWin32.SetProcessDPIAware(); } catch { }
            }

            // Multi-layer failsafe: ALWAYS restore native system cursor visibility on any crash or exit
            AppDomain.CurrentDomain.ProcessExit += (s, e) => LayeredTrailForm.SafeRestoreSystemCursorStatic();
            AppDomain.CurrentDomain.UnhandledException += (s, e) => LayeredTrailForm.SafeRestoreSystemCursorStatic();
            Application.ThreadException += (s, e) => LayeredTrailForm.SafeRestoreSystemCursorStatic();
            Application.ApplicationExit += (s, e) => LayeredTrailForm.SafeRestoreSystemCursorStatic();

            string themeArg = "";
            string styleArg = "";
            bool toggleTrailMode = false;
            bool toggleGuardMode = false;
            bool stopMode = false;
            bool startWithTrail = true;
            bool startWithGuard = true;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--toggle") toggleTrailMode = true;
                else if (args[i] == "--toggle-guard") { toggleGuardMode = true; startWithTrail = false; startWithGuard = true; }
                else if (args[i] == "--stop") stopMode = true;
                else if (args[i] == "--no-trail") startWithTrail = false;
                else if (args[i] == "--no-guard") startWithGuard = false;
                else if (args[i] == "--guard-only") { startWithTrail = false; startWithGuard = true; }
                else if (args[i] == "--theme" && i + 1 < args.Length) themeArg = args[++i];
                else if (args[i] == "--style" && i + 1 < args.Length) styleArg = args[++i];
            }

            // If toggling trail or guard on an already-running instance, send a clean IPC message!
            IntPtr runningHwnd = NativeWin32.FindWindow(null, LayeredTrailForm.WindowMarkerTitle);
            if (runningHwnd != IntPtr.Zero && (toggleTrailMode || toggleGuardMode) && !stopMode)
            {
                int msg = toggleGuardMode ? NativeWin32.WM_APP_TOGGLE_GUARD : NativeWin32.WM_APP_TOGGLE_TRAIL;
                NativeWin32.PostMessage(runningHwnd, msg, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            StopExistingGracefully();

            // Self-heal: ensure native cursor is visible and registry/Person cursors are refreshed
            LayeredTrailForm.ForceEnsureSystemCursorVisibleOnStartupOrStop();
            LayeredTrailForm.EnsureRegistryAnimatedNormalAndRefresh();

            if (stopMode)
            {
                return;
            }

            bool createdNew;
            using (Mutex mutex = new Mutex(true, MutexName, out createdNew))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new LayeredTrailForm(themeArg, styleArg, startWithTrail, startWithGuard));
            }
        }
    }
}
