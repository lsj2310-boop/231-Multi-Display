// 231 멀티 디스플레이 - 만든이: 231
// 트리플(다중) 모니터 배치를 3개의 프리셋으로 저장해 두고,
// 트레이 아이콘에서 선택하면 모니터 위치를 자동으로 바꿔 주는 프로그램.
// (C# 5 / .NET Framework 4.x - Windows 10/11 기본 포함 런타임으로 실행)

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml.Serialization;
using Microsoft.Win32;

[assembly: AssemblyTitle("231 멀티 디스플레이")]
[assembly: AssemblyDescription("모니터 배치 프리셋 전환 프로그램")]
[assembly: AssemblyProduct("231 멀티 디스플레이")]
[assembly: AssemblyCompany("231")]
[assembly: AssemblyCopyright("만든이: 231")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace M231
{
    // =====================================================================
    //  Win32 API (CCD: QueryDisplayConfig / SetDisplayConfig)
    // =====================================================================
    public static class Native
    {
        public const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;
        public const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020;
        public const uint SDC_APPLY = 0x00000080;
        public const uint SDC_SAVE_TO_DATABASE = 0x00000200;
        public const uint SDC_ALLOW_CHANGES = 0x00000400;
        public const uint PATH_ACTIVE = 0x00000001;
        public const uint MODE_SOURCE = 1;
        public const uint GET_TARGET_NAME = 2;
        public const int ERROR_INSUFFICIENT_BUFFER = 122;

        // DISPLAYCONFIG_PATH_INFO (72 bytes)
        [StructLayout(LayoutKind.Sequential)]
        public struct PATH
        {
            public uint SrcAdapterLow; public int SrcAdapterHigh; public uint SrcId; public uint SrcModeIdx; public uint SrcStatus;
            public uint TgtAdapterLow; public int TgtAdapterHigh; public uint TgtId; public uint TgtModeIdx;
            public uint OutputTech; public uint Rotation; public uint Scaling;
            public uint RefreshNum; public uint RefreshDen; public uint ScanLine; public int TargetAvailable; public uint TgtStatus;
            public uint Flags;
        }

        // DISPLAYCONFIG_MODE_INFO (64 bytes). 공용체 부분은 D0~D11 로 그대로 보존.
        // 소스 모드일 때: D0=width, D1=height, D2=pixelFormat, D3=position.x, D4=position.y
        [StructLayout(LayoutKind.Sequential)]
        public struct MODE
        {
            public uint InfoType; public uint Id; public uint AdapterLow; public int AdapterHigh;
            public uint D0, D1, D2, D3, D4, D5, D6, D7, D8, D9, D10, D11;
        }

        // DISPLAYCONFIG_TARGET_DEVICE_NAME (420 bytes)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct TARGET_NAME
        {
            public uint Type; public uint Size; public uint AdapterLow; public int AdapterHigh; public uint Id;
            public uint NameFlags; public uint OutputTech; public ushort EdidManufactureId; public ushort EdidProductCodeId;
            public uint ConnectorInstance;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string FriendlyName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DevicePath;
        }

        [DllImport("user32.dll")]
        public static extern int GetDisplayConfigBufferSizes(uint flags, out uint numPaths, out uint numModes);

        [DllImport("user32.dll")]
        public static extern int QueryDisplayConfig(uint flags, ref uint numPaths, [Out] PATH[] paths,
            ref uint numModes, [Out] MODE[] modes, IntPtr currentTopologyId);

        [DllImport("user32.dll")]
        public static extern int SetDisplayConfig(uint numPaths, [In] PATH[] paths, uint numModes, [In] MODE[] modes, uint flags);

        [DllImport("user32.dll")]
        public static extern int DisplayConfigGetDeviceInfo(ref TARGET_NAME request);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();
    }

    // =====================================================================
    //  데이터 모델 / 설정 저장
    // =====================================================================
    public class MonitorPos
    {
        public string DevicePath = "";
        public string FriendlyName = "";
        public int EdidMfg;
        public int EdidProduct;
        public int X, Y, Width, Height;
    }

    public class Preset
    {
        public string Name = "";
        public int ColorArgb;
        public string SavedAt = "";
        public List<MonitorPos> Monitors = new List<MonitorPos>();
    }

    public class AppSettings
    {
        public List<Preset> Presets = new List<Preset>();
        public int LastPreset = -1;
        public bool AutoApply = true;
        public bool ClickToCycle = true;   // 아이콘 클릭 시 다음 배치로 전환

        public static readonly Color[] DefaultColors =
        {
            Color.FromArgb(0, 120, 215),   // 1: 파랑
            Color.FromArgb(16, 137, 62),   // 2: 초록
            Color.FromArgb(232, 113, 0)    // 3: 주황
        };

        static string Dir
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "231MultiDisplay"); }
        }
        public static string FilePath { get { return Path.Combine(Dir, "settings.xml"); } }

        public static AppSettings Load()
        {
            AppSettings s = null;
            try
            {
                if (File.Exists(FilePath))
                    using (var fs = File.OpenRead(FilePath))
                        s = (AppSettings)new XmlSerializer(typeof(AppSettings)).Deserialize(fs);
            }
            catch { s = null; }
            if (s == null) s = new AppSettings();
            s.Normalize();
            return s;
        }

        void Normalize()
        {
            if (Presets == null) Presets = new List<Preset>();
            while (Presets.Count < 3) Presets.Add(new Preset());
            while (Presets.Count > 3) Presets.RemoveAt(3);
            for (int i = 0; i < 3; i++)
            {
                var p = Presets[i];
                if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "배치 " + (i + 1);
                if (p.ColorArgb == 0) p.ColorArgb = DefaultColors[i].ToArgb();
                if (p.Monitors == null) p.Monitors = new List<MonitorPos>();
                if (p.SavedAt == null) p.SavedAt = "";
            }
            if (LastPreset < -1 || LastPreset > 2) LastPreset = -1;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                string tmp = FilePath + ".tmp";
                using (var fs = File.Create(tmp))
                    new XmlSerializer(typeof(AppSettings)).Serialize(fs, this);
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception ex)
            {
                MessageBox.Show("설정 저장에 실패했습니다.\n" + ex.Message, "231 멀티 디스플레이",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }
    }

    // =====================================================================
    //  디스플레이 조회 / 적용
    // =====================================================================
    public class LiveMonitor
    {
        public int PathIndex;
        public int ModeIndex;
        public string DevicePath;
        public string FriendlyName;
        public int EdidMfg, EdidProduct;
        public int X, Y, Width, Height;
    }

    public class DisplaySnapshot
    {
        public Native.PATH[] Paths;
        public Native.MODE[] Modes;
        public List<LiveMonitor> Monitors = new List<LiveMonitor>();
    }

    public static class DisplayManager
    {
        public static DisplaySnapshot Query()
        {
            var snap = new DisplaySnapshot();
            for (int attempt = 0; attempt < 5 && snap.Paths == null; attempt++)
            {
                uint np, nm;
                int r = Native.GetDisplayConfigBufferSizes(Native.QDC_ONLY_ACTIVE_PATHS, out np, out nm);
                if (r != 0) throw new Win32Exception(r);
                var paths = new Native.PATH[np];
                var modes = new Native.MODE[nm];
                r = Native.QueryDisplayConfig(Native.QDC_ONLY_ACTIVE_PATHS, ref np, paths, ref nm, modes, IntPtr.Zero);
                if (r == Native.ERROR_INSUFFICIENT_BUFFER) continue;
                if (r != 0) throw new Win32Exception(r);
                Array.Resize(ref paths, (int)np);
                Array.Resize(ref modes, (int)nm);
                snap.Paths = paths;
                snap.Modes = modes;
            }
            if (snap.Paths == null) throw new InvalidOperationException("디스플레이 정보를 읽지 못했습니다.");

            int unnamed = 0;
            for (int i = 0; i < snap.Paths.Length; i++)
            {
                var p = snap.Paths[i];
                if ((p.Flags & Native.PATH_ACTIVE) == 0) continue;
                uint mi = p.SrcModeIdx;
                if (mi == 0xFFFFFFFF || mi >= snap.Modes.Length) continue;
                var m = snap.Modes[mi];
                if (m.InfoType != Native.MODE_SOURCE) continue;

                var tn = new Native.TARGET_NAME();
                tn.Type = Native.GET_TARGET_NAME;
                tn.Size = (uint)Marshal.SizeOf(typeof(Native.TARGET_NAME));
                tn.AdapterLow = p.TgtAdapterLow;
                tn.AdapterHigh = p.TgtAdapterHigh;
                tn.Id = p.TgtId;

                string devPath = "", fname = "";
                int mfg = 0, prod = 0;
                if (Native.DisplayConfigGetDeviceInfo(ref tn) == 0)
                {
                    devPath = tn.DevicePath ?? "";
                    fname = tn.FriendlyName ?? "";
                    mfg = tn.EdidManufactureId;
                    prod = tn.EdidProductCodeId;
                }
                if (string.IsNullOrEmpty(devPath))
                    devPath = "target:" + p.TgtAdapterHigh + ":" + p.TgtAdapterLow + ":" + p.TgtId;
                if (string.IsNullOrEmpty(fname))
                {
                    uint ot = p.OutputTech;
                    bool internalPanel = ot == 0x80000000 || ot == 6 || ot == 11 || ot == 13;
                    fname = internalPanel ? "내장 디스플레이" : "모니터 " + (++unnamed);
                }

                snap.Monitors.Add(new LiveMonitor
                {
                    PathIndex = i,
                    ModeIndex = (int)mi,
                    DevicePath = devPath,
                    FriendlyName = fname,
                    EdidMfg = mfg,
                    EdidProduct = prod,
                    Width = (int)m.D0,
                    Height = (int)m.D1,
                    X = unchecked((int)m.D3),
                    Y = unchecked((int)m.D4)
                });
            }
            return snap;
        }

        public static List<MonitorPos> Capture()
        {
            var snap = Query();
            return snap.Monitors.Select(m => new MonitorPos
            {
                DevicePath = m.DevicePath,
                FriendlyName = m.FriendlyName,
                EdidMfg = m.EdidMfg,
                EdidProduct = m.EdidProduct,
                X = m.X, Y = m.Y, Width = m.Width, Height = m.Height
            }).ToList();
        }

        public static List<MonitorPos> ToPositions(DisplaySnapshot snap)
        {
            return snap.Monitors.Select(m => new MonitorPos
            {
                DevicePath = m.DevicePath, FriendlyName = m.FriendlyName,
                X = m.X, Y = m.Y, Width = m.Width, Height = m.Height
            }).ToList();
        }

        static bool SameModel(LiveMonitor a, MonitorPos b)
        {
            return a.EdidMfg == b.EdidMfg && a.EdidProduct == b.EdidProduct && a.FriendlyName == b.FriendlyName;
        }
        static bool SameModel(LiveMonitor a, LiveMonitor b)
        {
            return a.EdidMfg == b.EdidMfg && a.EdidProduct == b.EdidProduct && a.FriendlyName == b.FriendlyName;
        }

        /// <summary>현재 연결된 모니터 ↔ 저장된 모니터 매칭 (연결 포트 경로 우선, 다음은 같은 모델이 1대뿐일 때)</summary>
        public static MonitorPos[] Match(List<LiveMonitor> live, List<MonitorPos> saved)
        {
            var result = new MonitorPos[live.Count];
            var used = new bool[saved.Count];

            for (int i = 0; i < live.Count; i++)
                for (int j = 0; j < saved.Count; j++)
                    if (!used[j] && string.Equals(live[i].DevicePath, saved[j].DevicePath, StringComparison.OrdinalIgnoreCase))
                    {
                        result[i] = saved[j]; used[j] = true; break;
                    }

            for (int i = 0; i < live.Count; i++)
            {
                if (result[i] != null) continue;
                var cands = new List<int>();
                for (int j = 0; j < saved.Count; j++)
                    if (!used[j] && SameModel(live[i], saved[j])) cands.Add(j);
                int liveSame = 0;
                for (int k = 0; k < live.Count; k++)
                    if (result[k] == null && SameModel(live[k], live[i])) liveSame++;
                if (cands.Count == 1 && liveSame == 1)
                {
                    result[i] = saved[cands[0]]; used[cands[0]] = true;
                }
            }
            return result;
        }

        /// <summary>프리셋의 모니터 구성이 지금 연결된 모니터와 정확히 같은가</summary>
        public static bool SameMonitorSet(DisplaySnapshot snap, Preset p)
        {
            if (p.Monitors.Count == 0 || p.Monitors.Count != snap.Monitors.Count) return false;
            return Match(snap.Monitors, p.Monitors).All(m => m != null);
        }

        /// <summary>지금 화면 배치가 프리셋과 똑같은가</summary>
        public static bool IsMatch(DisplaySnapshot snap, Preset p)
        {
            if (!SameMonitorSet(snap, p)) return false;
            var map = Match(snap.Monitors, p.Monitors);
            for (int i = 0; i < map.Length; i++)
                if (map[i].X != snap.Monitors[i].X || map[i].Y != snap.Monitors[i].Y) return false;
            return true;
        }

        public static string Signature(DisplaySnapshot snap)
        {
            return string.Join("|", snap.Monitors.Select(m => m.DevicePath.ToLowerInvariant()).OrderBy(s => s).ToArray());
        }

        public static string LayoutKey(DisplaySnapshot snap)
        {
            return string.Join("|", snap.Monitors
                .Select(m => m.DevicePath.ToLowerInvariant() + "@" + m.X + "," + m.Y + "," + m.Width + "x" + m.Height)
                .OrderBy(s => s).ToArray());
        }

        /// <summary>프리셋 적용. 경고 문구(없으면 null)를 반환하고, 실패하면 예외.</summary>
        public static string Apply(Preset preset)
        {
            var snap = Query();
            var map = Match(snap.Monitors, preset.Monitors);
            int matched = map.Count(m => m != null);
            if (matched == 0)
                throw new InvalidOperationException("이 프리셋에 저장된 모니터가 지금 하나도 연결되어 있지 않습니다.");

            var pos = new Dictionary<int, Point>();   // 소스 모드 인덱스 → 위치
            var width = new Dictionary<int, int>();
            for (int i = 0; i < map.Length; i++)
            {
                var lm = snap.Monitors[i];
                width[lm.ModeIndex] = lm.Width;
                if (map[i] != null && !pos.ContainsKey(lm.ModeIndex))
                    pos[lm.ModeIndex] = new Point(map[i].X, map[i].Y);
            }

            // 주 모니터(0,0)가 빠졌으면 원점에 가장 가까운 모니터를 주 모니터로 이동
            if (!pos.Values.Any(p => p.X == 0 && p.Y == 0))
            {
                Point o = pos.Values.OrderBy(p => (long)p.X * p.X + (long)p.Y * p.Y).First();
                foreach (var k in pos.Keys.ToList())
                    pos[k] = new Point(pos[k].X - o.X, pos[k].Y - o.Y);
            }

            // 프리셋에 없는 모니터는 오른쪽 끝에 붙임
            int right = pos.Max(kv => kv.Value.X + width[kv.Key]);
            int extra = 0;
            for (int i = 0; i < map.Length; i++)
            {
                var lm = snap.Monitors[i];
                if (map[i] != null || pos.ContainsKey(lm.ModeIndex)) continue;
                pos[lm.ModeIndex] = new Point(right, 0);
                right += lm.Width;
                extra++;
            }

            foreach (var kv in pos)
            {
                snap.Modes[kv.Key].D3 = unchecked((uint)kv.Value.X);
                snap.Modes[kv.Key].D4 = unchecked((uint)kv.Value.Y);
            }

            uint flags = Native.SDC_APPLY | Native.SDC_USE_SUPPLIED_DISPLAY_CONFIG |
                         Native.SDC_SAVE_TO_DATABASE | Native.SDC_ALLOW_CHANGES;
            int r = Native.SetDisplayConfig((uint)snap.Paths.Length, snap.Paths, (uint)snap.Modes.Length, snap.Modes, flags);
            if (r != 0)
                throw new Win32Exception(r, "모니터 위치 변경에 실패했습니다. (오류 코드 " + r + ")");

            var warn = new List<string>();
            int missing = preset.Monitors.Count - matched;
            if (missing > 0) warn.Add("프리셋의 모니터 " + missing + "대가 연결되어 있지 않습니다.");
            if (extra > 0) warn.Add("프리셋에 없는 모니터 " + extra + "대는 오른쪽 끝에 배치했습니다.");
            return warn.Count > 0 ? string.Join("\n", warn.ToArray()) : null;
        }
    }

    // =====================================================================
    //  그리기 도우미
    // =====================================================================
    static class Gfx
    {
        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var path = new GraphicsPath();
            float d = Math.Max(0.1f, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        public static Icon MakeIcon(Color bg, string text, int size)
        {
            using (var bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                g.Clear(Color.Transparent);
                using (var path = RoundRect(new RectangleF(0, 0, size - 1, size - 1), size * 0.22f))
                using (var b = new SolidBrush(bg))
                    g.FillPath(b, path);

                float fs = size * (text.Length == 1 ? 0.78f : 0.5f);
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    Font f = null;
                    try
                    {
                        for (; fs > 4; fs -= 0.5f)
                        {
                            if (f != null) f.Dispose();
                            f = new Font("Segoe UI", fs, FontStyle.Bold, GraphicsUnit.Pixel);
                            if (g.MeasureString(text, f, 1000, StringFormat.GenericTypographic).Width <= size * 0.92f) break;
                        }
                        g.DrawString(text, f, Brushes.White, new RectangleF(0, 0, size, size + 1), sf);
                    }
                    finally { if (f != null) f.Dispose(); }
                }
                IntPtr h = bmp.GetHicon();
                Icon tmp = Icon.FromHandle(h);
                Icon ico = (Icon)tmp.Clone();
                tmp.Dispose();
                Native.DestroyIcon(h);
                return ico;
            }
        }

        public static Bitmap Swatch(Color c, int size)
        {
            var bmp = new Bitmap(size, size);
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = RoundRect(new RectangleF(1, 1, size - 3, size - 3), size * 0.2f))
                using (var b = new SolidBrush(c))
                    g.FillPath(b, path);
            }
            return bmp;
        }
    }

    // =====================================================================
    //  모니터 배치 미리보기 컨트롤 (Windows 설정 화면 같은 모양)
    // =====================================================================
    class LayoutPreview : Control
    {
        public List<MonitorPos> Monitors;
        public Color Accent = Color.FromArgb(0, 120, 215);
        public string EmptyText = "저장된 배치 없음";

        public LayoutPreview()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint, true);
            BackColor = Color.FromArgb(32, 32, 32);
            ForeColor = Color.White;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.Clear(BackColor);

            if (Monitors == null || Monitors.Count == 0)
            {
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                using (var b = new SolidBrush(Color.FromArgb(150, 150, 150)))
                    g.DrawString(EmptyText, Font, b, ClientRectangle, sf);
                return;
            }

            int minX = Monitors.Min(m => m.X), minY = Monitors.Min(m => m.Y);
            int maxX = Monitors.Max(m => m.X + Math.Max(1, m.Width)), maxY = Monitors.Max(m => m.Y + Math.Max(1, m.Height));
            float margin = 12f;
            float sw = (Width - margin * 2) / (float)Math.Max(1, maxX - minX);
            float sh = (Height - margin * 2) / (float)Math.Max(1, maxY - minY);
            float s = Math.Max(0.0001f, Math.Min(sw, sh));
            float ox = (Width - (maxX - minX) * s) / 2f, oy = (Height - (maxY - minY) * s) / 2f;

            var ordered = Monitors.OrderBy(m => m.X).ThenBy(m => m.Y).ToList();
            for (int i = 0; i < ordered.Count; i++)
            {
                var m = ordered[i];
                var r = new RectangleF(ox + (m.X - minX) * s + 2, oy + (m.Y - minY) * s + 2,
                                       Math.Max(4, m.Width * s - 4), Math.Max(4, m.Height * s - 4));
                bool primary = m.X == 0 && m.Y == 0;
                using (var path = Gfx.RoundRect(r, 4))
                using (var fill = new SolidBrush(primary ? Accent : Color.FromArgb(62, 62, 62)))
                using (var pen = new Pen(primary ? ControlPaint.Light(Accent) : Color.FromArgb(95, 95, 95)))
                {
                    g.FillPath(fill, path);
                    g.DrawPath(pen, path);
                }

                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                {
                    float big = Math.Max(8f, Math.Min(r.Height * 0.32f, 26f));
                    using (var f = new Font(Font.FontFamily, big, FontStyle.Regular, GraphicsUnit.Pixel))
                        g.DrawString((i + 1).ToString(), f, Brushes.White, new RectangleF(r.X, r.Y, r.Width, r.Height * (r.Height > 60 ? 0.72f : 1f)), sf);
                    if (r.Height > 60 && r.Width > 60)
                    {
                        string label = m.FriendlyName + (primary ? " (주)" : "");
                        using (var f = new Font(Font.FontFamily, Math.Max(8f, Math.Min(11f, r.Height * 0.11f)), FontStyle.Regular, GraphicsUnit.Pixel))
                        using (var b = new SolidBrush(Color.FromArgb(225, 255, 255, 255)))
                        {
                            g.DrawString(label, f, b, new RectangleF(r.X + 3, r.Bottom - r.Height * 0.34f, r.Width - 6, r.Height * 0.17f), sf);
                            g.DrawString(m.Width + "×" + m.Height, f, b, new RectangleF(r.X + 3, r.Bottom - r.Height * 0.18f, r.Width - 6, r.Height * 0.15f), sf);
                        }
                    }
                }
            }
        }
    }

    // =====================================================================
    //  디스플레이 변경 감지 창 (보이지 않음)
    // =====================================================================
    class DisplayWatcher : NativeWindow, IDisposable
    {
        public event Action DisplayChanged;
        public DisplayWatcher() { CreateHandle(new CreateParams { Caption = "231MultiDisplayWatcher" }); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x007E /*WM_DISPLAYCHANGE*/ || m.Msg == 0x0219 /*WM_DEVICECHANGE*/)
            {
                var h = DisplayChanged;
                if (h != null) h();
            }
            base.WndProc(ref m);
        }
        public void Dispose() { DestroyHandle(); }
    }

    static class Startup
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string ValueName = "231MultiDisplay";

        public static bool IsEnabled
        {
            get
            {
                try
                {
                    using (var k = Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && k.GetValue(ValueName) != null;
                }
                catch { return false; }
            }
        }

        public static void Set(bool on)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(ValueName, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(ValueName, false);
            }
        }
    }

    // =====================================================================
    //  트레이 애플리케이션
    // =====================================================================
    class TrayApp : ApplicationContext
    {
        public const string AppName = "231 멀티 디스플레이";
        public AppSettings Settings;
        public int ActivePreset = -1;
        public DisplaySnapshot LastSnapshot;

        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu;
        readonly DisplayWatcher watcher;
        readonly System.Windows.Forms.Timer debounce, poll;
        Icon currentIcon;
        SettingsForm form;
        string lastSignature, lastLayoutKey;
        int appliedPreset = -1;
        string appliedLayoutKey;
        bool busy;

        public TrayApp()
        {
            Settings = AppSettings.Load();

            menu = new ContextMenuStrip();
            menu.Font = new Font("Malgun Gothic", 9f);
            menu.Opening += (s, e) => { BuildMenu(); e.Cancel = false; };

            tray = new NotifyIcon { ContextMenuStrip = menu, Text = AppName, Visible = true };
            tray.MouseClick += (s, e) =>
            {
                if (e.Button != MouseButtons.Left) return;
                if (Settings.ClickToCycle) CycleNext(); else ShowTrayMenu();
            };

            debounce = new System.Windows.Forms.Timer { Interval = 1500 };
            debounce.Tick += (s, e) => { debounce.Stop(); CheckDisplays(true); };
            poll = new System.Windows.Forms.Timer { Interval = 3000 };
            poll.Tick += (s, e) => CheckDisplays(false);

            watcher = new DisplayWatcher();
            watcher.DisplayChanged += () => { debounce.Stop(); debounce.Start(); };

            CheckDisplays(true);
            poll.Start();

            if (Settings.Presets.All(p => p.Monitors.Count == 0))
            {
                OpenSettings();
                tray.ShowBalloonTip(5000, AppName,
                    "Windows 디스플레이 설정에서 모니터를 배치한 뒤 [현재 배치 저장]으로 프리셋을 만드세요.", ToolTipIcon.Info);
            }
        }

        public Icon CurrentIcon { get { return currentIcon; } }

        public Color PresetColor(int i) { return Color.FromArgb(Settings.Presets[i].ColorArgb); }

        void ShowTrayMenu()
        {
            var mi = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
            if (mi != null) mi.Invoke(tray, null);
        }

        // ---------- 상태 감지 ----------
        void CheckDisplays(bool force)
        {
            if (busy) return;
            DisplaySnapshot snap;
            try { snap = DisplayManager.Query(); } catch { return; }

            string sig = DisplayManager.Signature(snap);
            string key = DisplayManager.LayoutKey(snap);
            bool monitorsChanged = lastSignature != null && sig != lastSignature;
            bool layoutChanged = key != lastLayoutKey;
            lastSignature = sig;
            lastLayoutKey = key;

            if (monitorsChanged && Settings.AutoApply)
            {
                int target = -1;
                if (Settings.LastPreset >= 0 && DisplayManager.SameMonitorSet(snap, Settings.Presets[Settings.LastPreset]))
                    target = Settings.LastPreset;
                else
                    for (int i = 0; i < 3 && target < 0; i++)
                        if (DisplayManager.SameMonitorSet(snap, Settings.Presets[i])) target = i;

                if (target >= 0 && !DisplayManager.IsMatch(snap, Settings.Presets[target]))
                {
                    ApplyPreset(target, true);
                    return;
                }
            }

            if (force || layoutChanged) UpdateState(snap);
        }

        void UpdateState(DisplaySnapshot snap)
        {
            LastSnapshot = snap;
            int active = -1;
            for (int i = 0; i < 3 && active < 0; i++)
                if (DisplayManager.IsMatch(snap, Settings.Presets[i])) active = i;
            if (active < 0 && appliedPreset >= 0 && appliedLayoutKey == DisplayManager.LayoutKey(snap))
                active = appliedPreset;
            ActivePreset = active;
            RefreshIcon();
            if (form != null && !form.IsDisposed) form.RefreshAll();
        }

        public void RefreshIcon()
        {
            int size = Math.Max(16, SystemInformation.SmallIconSize.Width);
            Icon newIcon = ActivePreset >= 0
                ? Gfx.MakeIcon(PresetColor(ActivePreset), (ActivePreset + 1).ToString(), size)
                : Gfx.MakeIcon(Color.FromArgb(105, 105, 105), "231", size);
            tray.Icon = newIcon;
            if (currentIcon != null) currentIcon.Dispose();
            currentIcon = newIcon;

            string tip = ActivePreset >= 0
                ? AppName + "\n현재: " + (ActivePreset + 1) + ". " + Settings.Presets[ActivePreset].Name
                : AppName + "\n현재: 저장된 배치와 다름";
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
        }

        // ---------- 동작 ----------
        /// <summary>아이콘 클릭: 다음 저장된 배치로 전환 (1→2→3→1, 빈 프리셋은 건너뜀)</summary>
        public void CycleNext()
        {
            if (busy) return;
            int start = ActivePreset >= 0 ? ActivePreset : Settings.LastPreset;
            int next = -1;
            for (int k = 1; k <= 3 && next < 0; k++)
            {
                int i = (start + k + 3) % 3;
                if (start < 0) i = k - 1;
                if (Settings.Presets[i].Monitors.Count > 0) next = i;
            }
            if (next < 0)
            {
                tray.ShowBalloonTip(3000, AppName, "저장된 배치가 없습니다. 설정 창에서 [현재 배치 저장]을 먼저 해 주세요.", ToolTipIcon.Info);
                OpenSettings();
                return;
            }
            // 아이콘 색상/숫자를 먼저 바꿔서 바로 보이게 한 뒤 배치 적용
            ActivePreset = next;
            RefreshIcon();
            ApplyPreset(next, false, true);
        }

        public void ApplyPreset(int i, bool auto)
        {
            ApplyPreset(i, auto, false);
        }

        public void ApplyPreset(int i, bool auto, bool quiet)
        {
            var p = Settings.Presets[i];
            if (p.Monitors.Count == 0)
            {
                tray.ShowBalloonTip(2500, AppName, (i + 1) + "번 프리셋이 비어 있습니다. 먼저 [현재 배치 저장]을 하세요.", ToolTipIcon.Warning);
                return;
            }
            busy = true;
            try
            {
                string warn = DisplayManager.Apply(p);
                Settings.LastPreset = i;
                Settings.Save();
                appliedPreset = i;
                if (!quiet || warn != null)
                    tray.ShowBalloonTip(2500, (i + 1) + ". " + p.Name + (auto ? " 자동 적용" : " 적용"),
                        warn ?? "모니터 위치를 변경했습니다.", warn == null ? ToolTipIcon.Info : ToolTipIcon.Warning);
            }
            catch (Exception ex)
            {
                appliedPreset = -1;
                tray.ShowBalloonTip(4000, AppName + " - 적용 실패", ex.Message, ToolTipIcon.Error);
            }
            finally { busy = false; }

            try
            {
                var snap = DisplayManager.Query();
                lastSignature = DisplayManager.Signature(snap);
                lastLayoutKey = DisplayManager.LayoutKey(snap);
                appliedLayoutKey = appliedPreset == i ? lastLayoutKey : null;
                UpdateState(snap);
            }
            catch { }
        }

        public void SaveCurrent(int i)
        {
            var p = Settings.Presets[i];
            if (p.Monitors.Count > 0 &&
                MessageBox.Show((i + 1) + ". " + p.Name + "\n\n이미 저장된 배치가 있습니다. 현재 배치로 덮어쓸까요?",
                    AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
                return;
            try
            {
                p.Monitors = DisplayManager.Capture();
                p.SavedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                Settings.LastPreset = i;
                Settings.Save();
                appliedPreset = -1;
                tray.ShowBalloonTip(2000, AppName, (i + 1) + ". " + p.Name + "에 현재 배치(모니터 " + p.Monitors.Count + "대)를 저장했습니다.", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                MessageBox.Show("저장 실패: " + ex.Message, AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            ForceRefresh();
        }

        public void ClearPreset(int i)
        {
            var p = Settings.Presets[i];
            if (p.Monitors.Count == 0) return;
            if (MessageBox.Show((i + 1) + ". " + p.Name + " 의 저장된 배치를 지울까요?", AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            p.Monitors.Clear();
            p.SavedAt = "";
            if (Settings.LastPreset == i) Settings.LastPreset = -1;
            if (appliedPreset == i) appliedPreset = -1;
            Settings.Save();
            ForceRefresh();
        }

        public void ForceRefresh()
        {
            try { UpdateState(DisplayManager.Query()); } catch { }
        }

        public void OpenSettings()
        {
            if (form == null || form.IsDisposed)
            {
                form = new SettingsForm(this);
                form.FormClosed += (s, e) => { form = null; };
                form.Show();
            }
            else
            {
                if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
                form.Activate();
            }
        }

        public static void OpenWindowsDisplaySettings()
        {
            try { Process.Start("ms-settings:display"); }
            catch { try { Process.Start("control.exe", "desk.cpl"); } catch { } }
        }

        public static void ShowAbout()
        {
            MessageBox.Show(
                AppName + "  v1.1\n만든이: 231\n\n" +
                "• 트레이 아이콘 클릭 → 다음 배치로 전환 (1→2→3→1, 아이콘 색상·숫자 변경)\n" +
                "• 트레이 아이콘 오른쪽 클릭 → 메뉴 (배치 직접 선택, 저장, 설정)\n" +
                "• 아이콘 색상 = 지금 적용된 배치의 색 (회색 = 저장된 배치와 다름)\n" +
                "• Windows 디스플레이 설정에서 배치한 뒤 [현재 배치 저장]으로 등록\n" +
                "• 모니터 연결 시 자동 적용: 연결된 모니터 구성과 같은 프리셋을 자동으로 적용\n\n" +
                "설정 파일: " + AppSettings.FilePath,
                AppName + " 정보", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        void BuildMenu()
        {
            foreach (ToolStripItem it in menu.Items)
                if (it.Image != null) it.Image.Dispose();
            menu.Items.Clear();

            var title = new ToolStripMenuItem(AppName) { Enabled = false };
            title.Font = new Font(menu.Font, FontStyle.Bold);
            menu.Items.Add(title);
            menu.Items.Add(new ToolStripSeparator());

            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var p = Settings.Presets[i];
                bool empty = p.Monitors.Count == 0;
                var item = new ToolStripMenuItem((i + 1) + ".  " + p.Name + (empty ? "   (비어 있음)" : "   (모니터 " + p.Monitors.Count + "대)"));
                item.Image = Gfx.Swatch(PresetColor(i), 16);
                item.Enabled = !empty;
                if (ActivePreset == i) { item.Font = new Font(menu.Font, FontStyle.Bold); item.Text += "  ✔"; }
                item.Click += (s, e) => ApplyPreset(idx, false);
                menu.Items.Add(item);
            }
            menu.Items.Add(new ToolStripSeparator());

            var save = new ToolStripMenuItem("현재 배치를 프리셋에 저장");
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var p = Settings.Presets[i];
                var sub = new ToolStripMenuItem((i + 1) + ".  " + p.Name + (p.Monitors.Count > 0 ? "  (덮어쓰기)" : ""));
                sub.Image = Gfx.Swatch(PresetColor(i), 16);
                sub.Click += (s, e) => SaveCurrent(idx);
                save.DropDownItems.Add(sub);
            }
            menu.Items.Add(save);

            var settings = new ToolStripMenuItem("설정 창 열기...");
            settings.Font = new Font(menu.Font, FontStyle.Bold);
            settings.Click += (s, e) => OpenSettings();
            menu.Items.Add(settings);

            var winDisp = new ToolStripMenuItem("Windows 디스플레이 설정 열기");
            winDisp.Click += (s, e) => OpenWindowsDisplaySettings();
            menu.Items.Add(winDisp);
            menu.Items.Add(new ToolStripSeparator());

            var cyc = new ToolStripMenuItem("아이콘 클릭 시 다음 배치로 전환") { Checked = Settings.ClickToCycle };
            cyc.Click += (s, e) => SetClickToCycle(!Settings.ClickToCycle);
            menu.Items.Add(cyc);

            var auto = new ToolStripMenuItem("모니터 연결 시 자동 적용") { Checked = Settings.AutoApply };
            auto.Click += (s, e) => SetAutoApply(!Settings.AutoApply);
            menu.Items.Add(auto);

            var startup = new ToolStripMenuItem("Windows 시작 시 자동 실행") { Checked = Startup.IsEnabled };
            startup.Click += (s, e) => SetStartup(!Startup.IsEnabled);
            menu.Items.Add(startup);
            menu.Items.Add(new ToolStripSeparator());

            var about = new ToolStripMenuItem("정보 (만든이: 231)");
            about.Click += (s, e) => ShowAbout();
            menu.Items.Add(about);

            var exit = new ToolStripMenuItem("종료");
            exit.Click += (s, e) => ExitThread();
            menu.Items.Add(exit);
        }

        public void SetClickToCycle(bool on)
        {
            Settings.ClickToCycle = on;
            Settings.Save();
            if (form != null && !form.IsDisposed) form.RefreshAll();
        }

        public void SetAutoApply(bool on)
        {
            Settings.AutoApply = on;
            Settings.Save();
            if (form != null && !form.IsDisposed) form.RefreshAll();
        }

        public void SetStartup(bool on)
        {
            try { Startup.Set(on); }
            catch (Exception ex) { MessageBox.Show("자동 실행 설정 실패: " + ex.Message, AppName); }
            if (form != null && !form.IsDisposed) form.RefreshAll();
        }

        protected override void ExitThreadCore()
        {
            poll.Stop(); debounce.Stop();
            if (form != null && !form.IsDisposed) form.Close();
            tray.Visible = false;
            tray.Dispose();
            watcher.Dispose();
            if (currentIcon != null) currentIcon.Dispose();
            base.ExitThreadCore();
        }
    }

    // =====================================================================
    //  설정 창
    // =====================================================================
    class PresetCard : Panel
    {
        readonly TrayApp app;
        readonly int index;
        readonly Button colorBtn, btnApply, btnSave, btnClear;
        readonly TextBox nameBox;
        readonly LayoutPreview preview;
        readonly Label info, badge;
        readonly ToolTip tip = new ToolTip();
        bool active;

        public PresetCard(TrayApp app, int index)
        {
            this.app = app;
            this.index = index;
            Dock = DockStyle.Fill;
            Margin = new Padding(6);
            Padding = new Padding(12);
            BackColor = Color.White;

            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, BackColor = Color.White };
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 헤더: [번호/색상] [이름] [적용중]
            var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            colorBtn = new Button
            {
                Text = (index + 1).ToString(), Size = new Size(34, 30), FlatStyle = FlatStyle.Flat,
                ForeColor = Color.White, Font = new Font("Segoe UI", 11f, FontStyle.Bold), Margin = new Padding(0, 0, 8, 0),
                Cursor = Cursors.Hand
            };
            colorBtn.FlatAppearance.BorderSize = 0;
            colorBtn.Click += (s, e) => PickColor();
            tip.SetToolTip(colorBtn, "클릭하여 아이콘 색상 변경");

            nameBox = new TextBox { Dock = DockStyle.Fill, Font = new Font("Malgun Gothic", 11f), Margin = new Padding(0, 2, 8, 0), MaxLength = 30 };
            nameBox.Leave += (s, e) => CommitName();
            nameBox.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { CommitName(); e.SuppressKeyPress = true; } };
            tip.SetToolTip(nameBox, "프리셋 이름 (예: 회사, 집, 노트북 단독)");

            badge = new Label { Text = "● 적용 중", AutoSize = true, ForeColor = Color.White, Padding = new Padding(6, 4, 6, 4), Margin = new Padding(0, 3, 0, 0), Visible = false, Font = new Font("Malgun Gothic", 8.5f, FontStyle.Bold) };

            head.Controls.Add(colorBtn, 0, 0);
            head.Controls.Add(nameBox, 1, 0);
            head.Controls.Add(badge, 2, 0);

            preview = new LayoutPreview { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 6), MinimumSize = new Size(10, 120), Font = new Font("Malgun Gothic", 9f) };

            info = new Label { Dock = DockStyle.Fill, AutoSize = true, ForeColor = Color.FromArgb(100, 100, 100), Margin = new Padding(0, 0, 0, 8) };

            btnApply = new Button { Text = "이 배치 적용", Dock = DockStyle.Fill, Height = 38, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, Font = new Font("Malgun Gothic", 10f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 6), Cursor = Cursors.Hand };
            btnApply.FlatAppearance.BorderSize = 0;
            btnApply.Click += (s, e) => app.ApplyPreset(index, false);

            var row = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0) };
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 65));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 35));
            btnSave = new Button { Text = "현재 배치 저장", Dock = DockStyle.Fill, Height = 32, Margin = new Padding(0, 0, 4, 0) };
            btnSave.Click += (s, e) => app.SaveCurrent(index);
            btnClear = new Button { Text = "지우기", Dock = DockStyle.Fill, Height = 32, Margin = new Padding(4, 0, 0, 0) };
            btnClear.Click += (s, e) => app.ClearPreset(index);
            row.Controls.Add(btnSave, 0, 0);
            row.Controls.Add(btnClear, 1, 0);

            t.Controls.Add(head, 0, 0);
            t.Controls.Add(preview, 0, 1);
            t.Controls.Add(info, 0, 2);
            t.Controls.Add(btnApply, 0, 3);
            t.Controls.Add(row, 0, 4);
            Controls.Add(t);
        }

        void CommitName()
        {
            string n = nameBox.Text.Trim();
            if (n.Length == 0) n = "배치 " + (index + 1);
            if (n != app.Settings.Presets[index].Name)
            {
                app.Settings.Presets[index].Name = n;
                app.Settings.Save();
                app.RefreshIcon();
            }
        }

        void PickColor()
        {
            using (var dlg = new ColorDialog { Color = app.PresetColor(index), FullOpen = true })
            {
                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return;
                app.Settings.Presets[index].ColorArgb = Color.FromArgb(255, dlg.Color).ToArgb();
                app.Settings.Save();
                app.ForceRefresh();
            }
        }

        public void RefreshCard()
        {
            var p = app.Settings.Presets[index];
            Color c = app.PresetColor(index);
            active = app.ActivePreset == index;
            colorBtn.BackColor = c;
            btnApply.BackColor = p.Monitors.Count > 0 ? c : Color.FromArgb(190, 190, 190);
            btnApply.Enabled = p.Monitors.Count > 0;
            btnClear.Enabled = p.Monitors.Count > 0;
            badge.BackColor = c;
            badge.Visible = active;
            if (!nameBox.Focused) nameBox.Text = p.Name;
            preview.Accent = c;
            preview.Monitors = p.Monitors;
            preview.Invalidate();
            info.Text = p.Monitors.Count == 0
                ? "비어 있음 - 원하는 배치를 만든 뒤 [현재 배치 저장]"
                : "모니터 " + p.Monitors.Count + "대" + (string.IsNullOrEmpty(p.SavedAt) ? "" : "  ·  저장: " + p.SavedAt);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Color c = active ? app.PresetColor(index) : Color.FromArgb(220, 220, 220);
            int w = active ? 3 : 1;
            using (var pen = new Pen(c, w))
                e.Graphics.DrawRectangle(pen, w / 2, w / 2, Width - w, Height - w);
        }
    }

    class SettingsForm : Form
    {
        readonly TrayApp app;
        readonly LayoutPreview current;
        readonly Label currentInfo;
        readonly PresetCard[] cards = new PresetCard[3];
        readonly CheckBox chkAuto, chkStartup, chkCycle;
        bool loading;

        public SettingsForm(TrayApp app)
        {
            this.app = app;
            SuspendLayout();
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            Text = TrayApp.AppName + " - 설정";
            Font = new Font("Malgun Gothic", 9f);
            ClientSize = new Size(960, 680);
            MinimumSize = new Size(780, 600);
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = Color.FromArgb(243, 243, 243);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Padding = new Padding(16, 12, 16, 12) };
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 190));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            // 현재 배치 헤더
            var head = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, AutoSize = true, Margin = new Padding(6, 0, 6, 6) };
            head.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            head.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var lblCur = new Label { Text = "현재 모니터 배치", AutoSize = true, Font = new Font("Malgun Gothic", 12f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 2) };
            currentInfo = new Label { AutoSize = true, ForeColor = Color.FromArgb(90, 90, 90), Margin = new Padding(0) };
            var link = new LinkLabel { Text = "Windows 디스플레이 설정 열기", AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 6, 0, 0) };
            link.LinkClicked += (s, e) => TrayApp.OpenWindowsDisplaySettings();
            head.Controls.Add(lblCur, 0, 0);
            head.Controls.Add(link, 1, 0);
            head.Controls.Add(currentInfo, 0, 1);
            head.SetColumnSpan(currentInfo, 2);

            current = new LayoutPreview { Dock = DockStyle.Fill, Margin = new Padding(6, 0, 6, 8), EmptyText = "모니터 정보를 읽을 수 없습니다", Font = new Font("Malgun Gothic", 9f) };

            var lblPre = new Label
            {
                Text = "프리셋  (Windows 설정에서 배치 → [현재 배치 저장] / 트레이 아이콘 클릭할 때마다 1→2→3 순서로 전환)",
                AutoSize = true, Font = new Font("Malgun Gothic", 10f, FontStyle.Bold), Margin = new Padding(6, 4, 6, 4)
            };

            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new Padding(0) };
            for (int i = 0; i < 3; i++)
            {
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
                cards[i] = new PresetCard(app, i);
                grid.Controls.Add(cards[i], i, 0);
            }

            // 하단
            var bottom = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(6, 8, 6, 0) };
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bottom.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var flow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true, Margin = new Padding(0) };
            chkAuto = new CheckBox { Text = "모니터를 연결/분리하면 그 구성에 맞는 프리셋 자동 적용", AutoSize = true, Margin = new Padding(0, 4, 24, 4) };
            chkAuto.CheckedChanged += (s, e) => { if (!loading) app.SetAutoApply(chkAuto.Checked); };
            chkStartup = new CheckBox { Text = "Windows 시작 시 자동 실행", AutoSize = true, Margin = new Padding(0, 4, 24, 4) };
            chkStartup.CheckedChanged += (s, e) => { if (!loading) app.SetStartup(chkStartup.Checked); };
            chkCycle = new CheckBox { Text = "트레이 아이콘 클릭 시 다음 배치로 전환", AutoSize = true, Margin = new Padding(0, 4, 24, 4) };
            chkCycle.CheckedChanged += (s, e) => { if (!loading) app.SetClickToCycle(chkCycle.Checked); };
            flow.Controls.Add(chkCycle);
            flow.Controls.Add(chkAuto);
            flow.Controls.Add(chkStartup);
            var credit = new Label { Text = TrayApp.AppName + "  v1.1  ·  만든이: 231", AutoSize = true, ForeColor = Color.FromArgb(120, 120, 120), Anchor = AnchorStyles.Right, Margin = new Padding(0, 6, 0, 0) };
            bottom.Controls.Add(flow, 0, 0);
            bottom.Controls.Add(credit, 1, 0);

            root.Controls.Add(head, 0, 0);
            root.Controls.Add(current, 0, 1);
            root.Controls.Add(lblPre, 0, 2);
            root.Controls.Add(grid, 0, 3);
            root.Controls.Add(bottom, 0, 4);
            Controls.Add(root);
            ResumeLayout(false);

            RefreshAll();
        }

        public void RefreshAll()
        {
            loading = true;
            var snap = app.LastSnapshot;
            if (snap != null)
            {
                current.Monitors = DisplayManager.ToPositions(snap);
                current.Accent = app.ActivePreset >= 0 ? app.PresetColor(app.ActivePreset) : Color.FromArgb(110, 110, 110);
                currentInfo.Text = "연결된 모니터 " + snap.Monitors.Count + "대  ·  " +
                    (app.ActivePreset >= 0
                        ? "적용 중: " + (app.ActivePreset + 1) + ". " + app.Settings.Presets[app.ActivePreset].Name
                        : "저장된 프리셋과 일치하지 않음");
            }
            current.Invalidate();
            foreach (var c in cards) c.RefreshCard();
            chkAuto.Checked = app.Settings.AutoApply;
            chkCycle.Checked = app.Settings.ClickToCycle;
            chkStartup.Checked = Startup.IsEnabled;
            loading = false;
            if (app.CurrentIcon != null)
            {
                try { Icon = (Icon)app.CurrentIcon.Clone(); } catch { }
            }
        }
    }

    // =====================================================================
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mtx = new Mutex(true, "Local\\231MultiDisplay_SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("231 멀티 디스플레이가 이미 실행 중입니다.\n작업 표시줄 오른쪽 알림 영역(트레이)의 아이콘을 확인하세요.",
                        "231 멀티 디스플레이", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp());
                GC.KeepAlive(mtx);
            }
        }
    }
}
