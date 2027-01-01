// ==============================================================================
// HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 1 из 6
// ==============================================================================
// Файл: ModelsAndUtils.cs
// ==============================================================================

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace HiddifyMulti
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }

    // ==========================================================================
    // МОДЕЛИ ДАННЫХ И СОСТОЯНИЯ
    // ==========================================================================
    public class ServerNode
    {
        public int Uid { get; set; }
        public string Profile { get; set; } = "Основной";
        public int Id { get; set; }
        public string Uri { get; set; } = "";
        public string CanonKey { get; set; } = "";
        public string Name { get; set; } = "Без имени";
        public string Type { get; set; } = "PROXY";
        public string Addr { get; set; } = "—";
        public string Port { get; set; } = "—";
        public string Net { get; set; } = "tcp";
        public bool Insecure { get; set; }
        public int LocalPort { get; set; } = 3080;
        public string Ping { get; set; } = "—";
        public string Speed { get; set; } = "—";
        public string PingHistory { get; set; } = "";   // Последние 5 пингов через ';'
        public string SpeedHistory { get; set; } = "";  // Последние 5 скоростей через ';'
        public int ImageOk { get; set; } = -1;          // -1 = не проверялся, 1 = скачана, 0 = ошибка
        public bool Active { get; set; }
        public bool Fav { get; set; }
    }

    public class FullProxyParams
    {
        public string Proto { get; set; } = "";
        public string Uuid { get; set; } = "";
        public string Password { get; set; } = "";
        public string Method { get; set; } = "";
        public int Aid { get; set; } = 0;
        public string Addr { get; set; } = "";
        public int Port { get; set; } = 443;
        public string Net { get; set; } = "tcp";
        public string Security { get; set; } = "none";
        public string Sni { get; set; } = "";
        public string Host { get; set; } = "";
        public string Path { get; set; } = "/";
        public string ServiceName { get; set; } = "";
        public string Mode { get; set; } = "auto";
        public string Flow { get; set; } = "";
        public string Fp { get; set; } = "chrome";
        public string Pbk { get; set; } = "";
        public string Sid { get; set; } = "";
        public string Spx { get; set; } = "/";
        public string Alpn { get; set; } = "";
        public string Extra { get; set; } = "";
        public string PinnedCertSha256 { get; set; } = "";
        public string VerifyPeerCertByName { get; set; } = "";
        public string Encryption { get; set; } = "none";
        public string PacketEncoding { get; set; } = "";
        public string Obfs { get; set; } = "";
        public string ObfsPassword { get; set; } = "";
        public string Congestion { get; set; } = "bbr";
        public string UdpRelayMode { get; set; } = "native";
        public bool Insecure { get; set; } = false;
        public string WgPrivKey { get; set; } = "";
        public string WgPubKey { get; set; } = "";
        public string WgReserved { get; set; } = "";
        public string WgAddress { get; set; } = "172.19.0.1/30";
        public int Mtu { get; set; } = 1400;

        // Новые поля: Фрагментация TLS, Mux и TCP Brutal
        public bool TlsFragment { get; set; } = false;
        public string FragmentLength { get; set; } = "10-30";
        public string FragmentInterval { get; set; } = "10-20";
        public bool TlsRecordFragment { get; set; } = false;
        public string MuxProtocol { get; set; } = ""; // "", "h2mux", "smux", "yamux", "off"
        public int MuxMaxStreams { get; set; } = 8;
        public bool BrutalEnable { get; set; } = false;
        public int BrutalSpeedMbps { get; set; } = 100;
        public bool EchEnable { get; set; } = false;
        public string EchConfig { get; set; } = "";
        public string CoreType { get; set; } = ""; // "", "xray", "sing-box"
        public string Mldsa65Verify { get; set; } = "";
    }

    public class RunningSlotInfo
    {
        public Process? CoreProcess { get; set; }
        public List<Process> BridgeProcesses { get; set; } = new();
        public int LocalPort { get; set; }
        public string SlotDir { get; set; } = "";
        public bool IsTun { get; set; }
        public string Engine { get; set; } = "";
        public string Profile { get; set; } = "";
        public ServerNode Server { get; set; } = null!;
    }

    public class ProfileCacheEntry
    {
        public List<ServerNode> Servers { get; set; } = new();
        public int TopIndex { get; set; }
        public int FocusedUid { get; set; }
        public HashSet<int> SelectedUids { get; set; } = new();
    }

    public class DomainRouteItem
    {
        public ServerNode Server { get; set; } = null!;
        public FullProxyParams Params { get; set; } = null!;
        public List<string> Domains { get; set; } = new();
        public int BridgePort { get; set; } = 0;
    }

    public class PendingBatchJob
    {
        public List<ServerNode> Servers { get; set; } = new();
        public string Mode { get; set; } = "ping";
        public string Profile { get; set; } = "";
    }

    // ==========================================================================
    // РАБОТА С INI-ФАЙЛАМИ (ПОБАЙТОВЫЙ UTF-16 LE С BOM FF FE БЕЗ СБОЕВ WINAPI)
    // ==========================================================================
    public static class IniHelper
    {
        private static readonly object _iniLock = new();
        private static readonly Encoding Utf16Le = Encoding.Unicode;

        private static void WriteUtf16LeBytes(string path, string text)
        {
            text = text.TrimStart('\uFEFF');
            byte[] body = Utf16Le.GetBytes(text);
            byte[] full = new byte[2 + body.Length];
            full[0] = 0xFF;
            full[1] = 0xFE;
            Buffer.BlockCopy(body, 0, full, 2, body.Length);
            File.WriteAllBytes(path, full);
        }

        public static void EnsureUtf16Le(string path)
        {
            lock (_iniLock)
            {
                if (!File.Exists(path))
                {
                    WriteUtf16LeBytes(path, "");
                    return;
                }
                try
                {
                    byte[] bytes = File.ReadAllBytes(path);
                    if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                        return;

                    string content;
                    if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                        content = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
                    else
                        content = Encoding.UTF8.GetString(bytes);

                    WriteUtf16LeBytes(path, content);
                }
                catch { }
            }
        }

        private static string[] ReadAllLinesSafe(string path)
        {
            if (!File.Exists(path)) return Array.Empty<string>();
            EnsureUtf16Le(path);
            byte[] bytes = File.ReadAllBytes(path);
            string text = bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE
                ? Utf16Le.GetString(bytes, 2, bytes.Length - 2)
                : Utf16Le.GetString(bytes);
            return text.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
        }

        public static string Read(string path, string section, string key, string def = "")
        {
            lock (_iniLock)
            {
                string curSec = "";
                foreach (var raw in ReadAllLinesSafe(path))
                {
                    string line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        curSec = line[1..^1].Trim();
                        continue;
                    }
                    if (curSec.Equals(section, StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0 && line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                            return line[(eq + 1)..].Trim();
                    }
                }
                return def;
            }
        }

        public static int ReadInt(string path, string section, string key, int def = 0)
        {
            string val = Read(path, section, key, def.ToString());
            return int.TryParse(val.Trim(), out int res) ? res : def;
        }

        public static void Write(string path, string section, string key, string value)
        {
            lock (_iniLock)
            {
                var lines = ReadAllLinesSafe(path).ToList();
                int secStart = -1, secEnd = lines.Count, keyLine = -1;

                for (int i = 0; i < lines.Count; i++)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        if (secStart >= 0) { secEnd = i; break; }
                        if (t[1..^1].Trim().Equals(section, StringComparison.OrdinalIgnoreCase))
                            secStart = i;
                    }
                    else if (secStart >= 0 && !t.StartsWith(";") && !t.StartsWith("#"))
                    {
                        int eq = t.IndexOf('=');
                        if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                        {
                            keyLine = i;
                            break;
                        }
                    }
                }

                if (keyLine >= 0)
                {
                    lines[keyLine] = $"{key}={value}";
                }
                else if (secStart >= 0)
                {
                    int insertPos = secEnd;
                    while (insertPos > secStart + 1 && string.IsNullOrWhiteSpace(lines[insertPos - 1]))
                        insertPos--;
                    lines.Insert(insertPos, $"{key}={value}");
                }
                else
                {
                    while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
                        lines.RemoveAt(lines.Count - 1);
                    if (lines.Count > 0)
                        lines.Add("");
                    lines.Add($"[{section}]");
                    lines.Add($"{key}={value}");
                }

                while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
                    lines.RemoveAt(lines.Count - 1);

                WriteUtf16LeBytes(path, lines.Count > 0 ? string.Join("\r\n", lines) + "\r\n" : "");
            }
        }

        public static void DeleteKey(string path, string section, string key)
        {
            lock (_iniLock)
            {
                if (!File.Exists(path)) return;
                var lines = ReadAllLinesSafe(path).ToList();
                string curSec = "";
                bool changed = false;

                for (int i = lines.Count - 1; i >= 0; i--)
                {
                    string t = lines[i].Trim();
                    if (t.StartsWith("[") && t.EndsWith("]"))
                    {
                        curSec = t[1..^1].Trim();
                    }
                    else if (curSec.Equals(section, StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = t.IndexOf('=');
                        if (eq > 0 && t[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                        {
                            lines.RemoveAt(i);
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    while (lines.Count > 0 && string.IsNullOrWhiteSpace(lines[^1]))
                        lines.RemoveAt(lines.Count - 1);
                    WriteUtf16LeBytes(path, lines.Count > 0 ? string.Join("\r\n", lines) + "\r\n" : "");
                }
            }
        }

        public static Dictionary<string, string> ReadSection(string path, string section)
        {
            lock (_iniLock)
            {
                var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string curSec = "";
                foreach (var raw in ReadAllLinesSafe(path))
                {
                    string line = raw.Trim();
                    if (string.IsNullOrEmpty(line) || line.StartsWith(";") || line.StartsWith("#")) continue;
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        curSec = line[1..^1].Trim();
                        continue;
                    }
                    if (curSec.Equals(section, StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0)
                        {
                            string k = line[..eq].Trim();
                            string v = line[(eq + 1)..].Trim();
                            if (!string.IsNullOrEmpty(k))
                                dict[k] = v;
                        }
                    }
                }
                return dict;
            }
        }
    }

    // ==========================================================================
    // СИСТЕМНЫЕ УТИЛИТЫ: CRC32, ПОРТЫ (WINAPI), ПРОКСИ WINDOWS, ПРАВА АДМИНА
    // ==========================================================================
    public static class SystemUtils
    {
        [DllImport("ntdll.dll")]
        private static extern uint RtlComputeCrc32(uint dwInitial, byte[] pData, int iLen);

        [DllImport("wininet.dll", SetLastError = true)]
        private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, uint reserved = 0);

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public int owningPid;
        }

        public static string CalcCrc32(string input)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(input);
            uint crc = RtlComputeCrc32(0, bytes, bytes.Length);
            return crc.ToString("x8");
        }

        public static bool IsAdministrator()
        {
            using var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }

        public static bool IsPortInUse(int port)
        {
            var props = IPGlobalProperties.GetIPGlobalProperties();
            return props.GetActiveTcpListeners().Any(ep => ep.Port == port);
        }

        public static (int pid, string name)? GetPortOwnerProcess(int port)
        {
            int bufferSize = 0;
            // AF_INET = 2, TCP_TABLE_OWNER_PID_LISTENER = 3
            GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, false, 2, 3);
            if (bufferSize <= 0) return null;

            IntPtr tcpTablePtr = Marshal.AllocHGlobal(bufferSize);
            try
            {
                if (GetExtendedTcpTable(tcpTablePtr, ref bufferSize, false, 2, 3) == 0)
                {
                    int rowCount = Marshal.ReadInt32(tcpTablePtr);
                    IntPtr rowPtr = tcpTablePtr + 4;
                    int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

                    for (int i = 0; i < rowCount; i++)
                    {
                        var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                        int localPort = ((ushort)row.localPort >> 8) | (((ushort)row.localPort & 0xFF) << 8);
                        if (localPort == port && row.owningPid > 0)
                        {
                            try
                            {
                                var p = Process.GetProcessById(row.owningPid);
                                return (row.owningPid, p.ProcessName + ".exe");
                            }
                            catch { }
                        }
                        rowPtr += rowSize;
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(tcpTablePtr);
            }
            return null;
        }

        public static void SetWindowsSystemProxy(bool enable, string proxyAddr = "")
        {
            const string regPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(regPath, true);
                if (key != null)
                {
                    if (enable && !string.IsNullOrEmpty(proxyAddr))
                    {
                        key.SetValue("ProxyEnable", 1, RegistryValueKind.DWord);
                        key.SetValue("ProxyServer", proxyAddr, RegistryValueKind.String);
                        key.SetValue("ProxyOverride",
                            "localhost;127.*;10.*;172.16.*;172.17.*;172.18.*;172.19.*;172.20.*;172.21.*;172.22.*;172.23.*;172.24.*;172.25.*;172.26.*;172.27.*;172.28.*;172.29.*;172.30.*;172.31.*;192.168.*;<local>",
                            RegistryValueKind.String);
                    }
                    else
                    {
                        key.SetValue("ProxyEnable", 0, RegistryValueKind.DWord);
                    }
                }
                InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0);
                InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0);
            }
            catch { }
        }

        public static async Task<bool> CheckTcpPortQuickAsync(string host, int port, int timeoutMs = 1500)
        {
            if (string.IsNullOrWhiteSpace(host) || port <= 0) return false;
            try
            {
                using var client = new TcpClient();
                using var cts = new CancellationTokenSource(timeoutMs);
                await client.ConnectAsync(host, port, cts.Token);
                return client.Connected;
            }
            catch
            {
                return false;
            }
        }
    }
}
