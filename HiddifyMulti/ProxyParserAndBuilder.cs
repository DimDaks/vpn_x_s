// ==============================================================================
// HiddifyMulti v86 — C# (.NET Windows Forms) Port — МОДУЛЬ 2 из 6
// ==============================================================================
// Файл: ProxyParserAndBuilder.cs
// Содержит: полный парсер URI (VLESS, VMess, Trojan, SS, HY2, TUIC, WireGuard),
// настраиваемую нормализацию транспортов (raw/none/splithttp/h2), авто-аудит
// параметров XHTTP, канонический ключ дедупликации и генераторы JSON
// для ядер xray.exe и sing-box.exe.
// ==============================================================================

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Web;

namespace HiddifyMulti
{
    public class TransportNormalizationOptions
    {
        public bool ReplaceRawWithTcp { get; set; } = true;
        public bool ReplaceNoneWithTcp { get; set; } = true;
        public bool ReplaceSplitHttpWithXhttp { get; set; } = true;
        public bool ReplaceH2WithHttp { get; set; } = true;
        public bool HiddifyCompatTls { get; set; } = true;

        public string Normalize(string? net)
        {
            string n = (net ?? "").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(n)) return "tcp";
            if (n == "raw" && ReplaceRawWithTcp) return "tcp";
            if (n == "none" && ReplaceNoneWithTcp) return "tcp";
            if (n == "splithttp" && ReplaceSplitHttpWithXhttp) return "xhttp";
            if ((n == "h2" || n == "http2") && ReplaceH2WithHttp) return "http";
            return n;
        }
    }

    public static class ProxyUriParser
    {
        private static readonly TransportNormalizationOptions DefaultTransportOpts = new();

        public static string CleanUri(string? str)
        {
            if (string.IsNullOrEmpty(str)) return "";
            return Regex.Replace(str.Trim(' ', '\t', '\r', '\n', '\uFEFF', '\0'), @"[\r\n\0]", "");
        }

        public static string DecodeBase64Utf8(string b64)
        {
            try
            {
                b64 = b64.Trim().Replace('-', '+').Replace('_', '/');
                int mod = b64.Length % 4;
                if (mod != 0) b64 += new string('=', 4 - mod);
                byte[] bytes = Convert.FromBase64String(b64);
                return Encoding.UTF8.GetString(bytes);
            }
            catch
            {
                return "";
            }
        }

        public static string UrlDecode(string str)
        {
            if (string.IsNullOrEmpty(str)) return "";
            try { return HttpUtility.UrlDecode(str, Encoding.UTF8) ?? str; }
            catch { return str; }
        }

        public static string NormalizeAndAuditUri(string uri)
        {
            uri = CleanUri(uri);
            var m = Regex.Match(uri, @"^([a-zA-Z0-9]+)://(.*)$");
            if (!m.Success) return uri;

            string proto = m.Groups[1].Value.ToLowerInvariant();
            string rest = m.Groups[2].Value;
            if (proto == "vmess" && !rest.Contains('@')) return uri;

            int hashPos = rest.IndexOf('#');
            string tagPart = hashPos >= 0 ? rest.Substring(hashPos) : "";
            string mainPart = hashPos >= 0 ? rest.Substring(0, hashPos) : rest;

            int qPos = mainPart.IndexOf('?');
            string queryPart = qPos >= 0 ? mainPart.Substring(qPos + 1) : "";
            string authHost = qPos >= 0 ? mainPart.Substring(0, qPos) : mainPart;

            int atPos = authHost.LastIndexOf('@');
            string userInfo = atPos >= 0 ? authHost.Substring(0, atPos + 1) : "";
            string hostPort = atPos >= 0 ? authHost.Substring(atPos + 1) : authHost;
            hostPort = Regex.Replace(hostPort, @"\.+(?=:|$)", "");
            authHost = userInfo + hostPort;

            if (!string.IsNullOrEmpty(queryPart))
            {
                queryPart = Regex.Replace(queryPart, @"[\s\x00-\x1F]+", "");
                bool isXhttp = (proto == "vless" || proto == "trojan") && Regex.IsMatch(queryPart, @"(^|&)(?:type=xhttp|type=splithttp)(&|$)", RegexOptions.IgnoreCase);
                bool hasExtra = false;
                var newParams = new List<string>();

                foreach (var field in queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = field.IndexOf('=');
                    if (eq > 0)
                    {
                        string k = field.Substring(0, eq);
                        string v = field.Substring(eq + 1);
                        string kl = k.ToLowerInvariant();

                        if (kl == "host" || kl == "sni")
                        {
                            v = Regex.Replace(v, @"\.+$", "");
                            newParams.Add($"{k}={v}");
                        }
                        else if (kl == "extra")
                        {
                            if (string.IsNullOrWhiteSpace(v)) continue;
                            hasExtra = true;
                            string decExt = Regex.Replace(UrlDecode(v), @"[\r\n\t]+", "");
                            int openB = decExt.Count(c => c == '{');
                            int closeB = decExt.Count(c => c == '}');
                            if (openB > closeB) decExt += new string('}', openB - closeB);

                            if (Regex.IsMatch(decExt, @"""maxConcurrency""\s*:\s*""1-1"""))
                            {
                                decExt = Regex.Replace(decExt, @"""maxConcurrency""\s*:\s*""1-1""", @"""maxConcurrency"":""8-16""");
                                decExt = Regex.Replace(decExt, @"""hMaxRequestTimes""\s*:\s*""[^""]*""", @"""hMaxRequestTimes"":""2000-4000""");
                                decExt = Regex.Replace(decExt, @"""hMaxReusableSecs""\s*:\s*""[^""]*""", @"""hMaxReusableSecs"":""3600-7200""");
                            }
                            newParams.Add($"{k}={Uri.EscapeDataString(decExt)}");
                        }
                        else
                        {
                            newParams.Add($"{k}={v}");
                        }
                    }
                    else
                    {
                        newParams.Add(field);
                    }
                }

                if (isXhttp && !hasExtra)
                {
                    string extraOptimal = "%7B%22xPaddingBytes%22%3A%22100-1000%22%2C%22xmux%22%3A%7B%22maxConcurrency%22%3A%228-16%22%2C%22hMaxRequestTimes%22%3A%222000-4000%22%2C%22hMaxReusableSecs%22%3A%223600-7200%22%7D%7D";
                    newParams.Add($"extra={extraOptimal}");
                }
                queryPart = string.Join("&", newParams);
            }

            string res = $"{proto}://{authHost}";
            if (!string.IsNullOrEmpty(queryPart)) res += $"?{queryPart}";
            return res + tagPart;
        }

        public static string InjectXhttpExtra(string uri)
        {
            if (!Regex.IsMatch(uri, @"^vless://", RegexOptions.IgnoreCase) ||
                !Regex.IsMatch(uri, @"[?&]type=(?:xhttp|splithttp)(?:&|#|$)", RegexOptions.IgnoreCase))
                return uri;

            string extraEncoded = "%7B%22xPaddingBytes%22%3A%22100-1000%22%2C%22xmux%22%3A%7B%22maxConcurrency%22%3A%228-16%22%2C%22hMaxRequestTimes%22%3A%222000-4000%22%2C%22hMaxReusableSecs%22%3A%223600-7200%22%7D%7D";
            int hashPos = uri.IndexOf('#');
            string basePart = hashPos >= 0 ? uri.Substring(0, hashPos) : uri;
            string tagPart = hashPos >= 0 ? uri.Substring(hashPos) : "";

            var m = Regex.Match(basePart, @"([?&])extra=([^&#]+)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string decExt = Regex.Replace(UrlDecode(m.Groups[2].Value), @"[\r\n\t]+", "");
                int openB = decExt.Count(c => c == '{');
                int closeB = decExt.Count(c => c == '}');
                if (openB > closeB) decExt += new string('}', openB - closeB);

                if (Regex.IsMatch(decExt, @"""maxConcurrency""\s*:\s*""1-1"""))
                {
                    decExt = Regex.Replace(decExt, @"""maxConcurrency""\s*:\s*""1-1""", @"""maxConcurrency"":""8-16""");
                    decExt = Regex.Replace(decExt, @"""hMaxRequestTimes""\s*:\s*""[^""]*""", @"""hMaxRequestTimes"":""2000-4000""");
                    decExt = Regex.Replace(decExt, @"""hMaxReusableSecs""\s*:\s*""[^""]*""", @"""hMaxReusableSecs"":""3600-7200""");
                }
                basePart = Regex.Replace(basePart, @"([?&])extra=[^&#]+", $"$1extra={Uri.EscapeDataString(decExt)}", RegexOptions.IgnoreCase);
            }
            else if (Regex.IsMatch(basePart, @"([?&])extra=(?=&|$)", RegexOptions.IgnoreCase))
            {
                basePart = Regex.Replace(basePart, @"([?&])extra=(?=&|$)", $"$1extra={extraEncoded}", RegexOptions.IgnoreCase);
            }
            else
            {
                basePart += (basePart.Contains('?') ? "&" : "?") + $"extra={extraEncoded}";
            }
            return basePart + tagPart;
        }

        public static string SetOrRemoveUriParam(string uri, string paramName, string paramVal)
        {
            var m = Regex.Match(uri, @"^([a-zA-Z0-9]+)://(.*)$");
            if (!m.Success) return uri;
            string proto = m.Groups[1].Value.ToLowerInvariant();
            string rest = m.Groups[2].Value;
            if (proto == "vmess" && !rest.Contains('@')) return uri;

            int hashPos = rest.IndexOf('#');
            string tagPart = hashPos >= 0 ? rest.Substring(hashPos) : "";
            string mainPart = hashPos >= 0 ? rest.Substring(0, hashPos) : rest;

            int qPos = mainPart.IndexOf('?');
            string basePart = qPos >= 0 ? mainPart.Substring(0, qPos) : mainPart;
            string queryPart = qPos >= 0 ? mainPart.Substring(qPos + 1) : "";

            var newParams = new List<string>();
            bool found = false;

            if (!string.IsNullOrEmpty(queryPart))
            {
                foreach (var field in queryPart.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = field.IndexOf('=');
                    string k = eq >= 0 ? field.Substring(0, eq) : field;
                    if (k.Equals(paramName, StringComparison.OrdinalIgnoreCase))
                    {
                        found = true;
                        if (!string.IsNullOrEmpty(paramVal))
                            newParams.Add($"{paramName}={paramVal}");
                    }
                    else
                    {
                        newParams.Add(field);
                    }
                }
            }

            if (!found && !string.IsNullOrEmpty(paramVal))
                newParams.Add($"{paramName}={paramVal}");

            string qStr = string.Join("&", newParams);
            return $"{proto}://{basePart}{(string.IsNullOrEmpty(qStr) ? "" : "?" + qStr)}{tagPart}";
        }

        public static string PrepareUriForExternalExport(string uri)
        {
            var p = ParseFull(uri, new TransportNormalizationOptions
            {
                ReplaceRawWithTcp = false,
                ReplaceNoneWithTcp = false,
                ReplaceSplitHttpWithXhttp = false,
                ReplaceH2WithHttp = false,
                HiddifyCompatTls = false
            });
            if (p == null) return uri;

            // Убираем внутренний тег выбора ядра программы (?core=...)
            string res = SetOrRemoveUriParam(uri, "core", "");

            // Для Xray 26+ в v2rayN: если включён allowInsecure=1 и Host отличается от SNI, а vcn не задан — прописываем vcn
            if (p.Security == "tls" && p.Insecure && string.IsNullOrEmpty(p.VerifyPeerCertByName) &&
                !string.IsNullOrEmpty(p.Host) && !p.Host.Equals(p.Sni, StringComparison.OrdinalIgnoreCase))
            {
                string vcnVal = p.Host.EndsWith(".ssl.fastly.net", StringComparison.OrdinalIgnoreCase)
                    ? "default.ssl.fastly.net,*.fastly.com"
                    : p.Host;
                res = SetOrRemoveUriParam(res, "vcn", Uri.EscapeDataString(vcnVal));
            }

            return res;
        }

        public static string GetCanonicalProxyKey(string uri, TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            uri = CleanUri(uri);
            var m = Regex.Match(uri, @"^([a-zA-Z0-9]+)://(.*)$");
            if (!m.Success) return uri;

            string proto = m.Groups[1].Value.ToLowerInvariant();
            string rest = m.Groups[2].Value;
            int hashPos = rest.IndexOf('#');
            if (hashPos >= 0) rest = rest.Substring(0, hashPos);

            if (proto == "vmess" && !rest.Contains('@'))
            {
                string jsonStr = DecodeBase64Utf8(rest);
                if (!string.IsNullOrEmpty(jsonStr))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(jsonStr);
                        var r = doc.RootElement;
                        string GetS(string p) => r.TryGetProperty(p, out var el) ? el.ToString().Trim().ToLowerInvariant() : "";
                        string netNorm = opts.Normalize(GetS("net"));
                        return $"vmess|{GetS("add")}|{GetS("port")}|{GetS("id")}|{netNorm}|{(r.TryGetProperty("path", out var ep) ? ep.ToString().Trim() : "")}|{GetS("host")}|{GetS("tls")}|{GetS("sni")}|{GetS("alpn")}";
                    }
                    catch { }
                }
            }

            int qPos = rest.IndexOf('?');
            string queryStr = "";
            if (qPos >= 0)
            {
                queryStr = rest.Substring(qPos + 1);
                rest = rest.Substring(0, qPos);
            }

            int atPos = rest.LastIndexOf('@');
            string userPart = atPos >= 0 ? rest.Substring(0, atPos) : "";
            string hostPart = atPos >= 0 ? rest.Substring(atPos + 1).ToLowerInvariant() : rest.ToLowerInvariant();

            var paramsList = new List<string>();
            if (!string.IsNullOrEmpty(queryStr))
            {
                foreach (var field in queryStr.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = field.IndexOf('=');
                    string k = (eq >= 0 ? field.Substring(0, eq) : field).Trim().ToLowerInvariant();
                    string v = eq >= 0 ? UrlDecode(field.Substring(eq + 1)).Trim() : "";
                    if (string.IsNullOrEmpty(k) || string.IsNullOrEmpty(v)) continue;
                    if (k == "spx" || k == "packetencoding" ||
                        (k == "headertype" && v.Equals("none", StringComparison.OrdinalIgnoreCase)) ||
                        (k == "encryption" && v.Equals("none", StringComparison.OrdinalIgnoreCase)))
                        continue;

                    if (k == "type")
                        v = opts.Normalize(v);

                    paramsList.Add($"{k}={v}");
                }
            }
            paramsList.Sort(StringComparer.Ordinal);
            return $"{proto}|{userPart}|{hostPart}|{string.Join("&", paramsList)}";
        }

        public static (string type, string name, string addr, string port, string net, bool insecure) ParseSummary(
            string uri, TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            uri = CleanUri(uri);
            string type = "PROXY", name = "Без имени", addr = "—", port = "—", net = "tcp";
            bool insecure = false;

            var m = Regex.Match(uri, @"^([a-zA-Z0-9]+)://(.*)$");
            if (!m.Success) return (type, name, addr, port, net, insecure);

            string proto = m.Groups[1].Value.ToLowerInvariant();
            string rest = m.Groups[2].Value;

            type = proto switch
            {
                "vless" => "VLESS",
                "vmess" => "VMESS",
                "trojan" => "TROJAN",
                "hy2" or "hysteria2" => "HY2",
                "ss" => "SS",
                "wireguard" => "WG",
                _ => proto.ToUpperInvariant()
            };

            int hashPos = rest.IndexOf('#');
            if (hashPos >= 0)
            {
                name = UrlDecode(rest.Substring(hashPos + 1));
                rest = rest.Substring(0, hashPos);
            }

            if (proto == "vmess" && !rest.Contains('@'))
            {
                string jsonStr = DecodeBase64Utf8(rest);
                if (!string.IsNullOrEmpty(jsonStr))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(jsonStr);
                        var r = doc.RootElement;
                        if (r.TryGetProperty("ps", out var ps) && !string.IsNullOrWhiteSpace(ps.GetString()))
                            name = ps.GetString()!;
                        if (r.TryGetProperty("add", out var add)) addr = add.ToString();
                        if (r.TryGetProperty("port", out var prt)) port = prt.ToString();
                        if (r.TryGetProperty("net", out var nt) && !string.IsNullOrEmpty(nt.GetString()))
                            net = opts.Normalize(nt.GetString());
                        if (r.TryGetProperty("tls", out var tls) && !string.IsNullOrEmpty(tls.GetString()) && tls.GetString() != "none")
                            net += "+" + tls.GetString();
                        if (r.TryGetProperty("allowInsecure", out var ins) &&
                            (ins.ValueKind == JsonValueKind.True || ins.ToString() == "1" || ins.ToString().Equals("true", StringComparison.OrdinalIgnoreCase)))
                        {
                            insecure = true;
                            net += " ⚠";
                        }
                        return (type, name, addr, port, net, insecure);
                    }
                    catch { }
                }
            }

            int qPos = rest.IndexOf('?');
            string queryStr = "";
            if (qPos >= 0)
            {
                queryStr = rest.Substring(qPos + 1);
                rest = rest.Substring(0, qPos);
            }

            int atPos = rest.LastIndexOf('@');
            string hostPort = atPos >= 0 ? rest.Substring(atPos + 1) : rest;
            int qInHp = hostPort.IndexOf('?');
            if (qInHp >= 0) hostPort = hostPort.Substring(0, qInHp);

            var mV6 = Regex.Match(hostPort, @"^\[([^\]]+)\]:(\d+)");
            var mHp = Regex.Match(hostPort, @"^([^:/]+):(\d+)");
            if (mV6.Success) { addr = mV6.Groups[1].Value; port = mV6.Groups[2].Value; }
            else if (mHp.Success) { addr = mHp.Groups[1].Value; port = mHp.Groups[2].Value; }
            else { addr = hostPort; }

            if (name == "Без имени" || string.IsNullOrWhiteSpace(name))
                name = $"{addr}:{port}";

            string netType = "tcp", secType = "";
            bool isIns = false;
            if (!string.IsNullOrEmpty(queryStr))
            {
                foreach (var field in queryStr.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = field.IndexOf('=');
                    if (eq > 0)
                    {
                        string k = field.Substring(0, eq).ToLowerInvariant();
                        string v = UrlDecode(field.Substring(eq + 1)).ToLowerInvariant();
                        if (k == "type" && v != "") netType = opts.Normalize(v);
                        else if (k == "security" && v != "" && v != "none") secType = v;
                        else if ((k == "insecure" || k == "allowinsecure") && (v == "1" || v == "true")) isIns = true;
                    }
                }
            }

            if (proto == "hy2" || proto == "hysteria2" || proto == "tuic")
            {
                netType = "quic";
                if (secType == "") secType = "tls";
            }
            else if (proto == "wireguard") netType = "wg";
            else if (isIns || (secType == "" && (proto == "vless" || proto == "trojan"))) insecure = true;

            if (isIns) insecure = true;
            net = secType != "" ? $"{netType}+{secType}" : netType;
            if (insecure) net += " ⚠";
            return (type, name, addr, port, net, insecure);
        }

        public static FullProxyParams? ParseFull(string uri, TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            uri = CleanUri(uri);
            var m = Regex.Match(uri, @"^([a-zA-Z0-9]+)://(.*)$");
            if (!m.Success) return null;

            string scheme = m.Groups[1].Value.ToLowerInvariant();
            if (scheme == "hysteria2") scheme = "hy2";

            string rest = m.Groups[2].Value;
            int hashPos = rest.IndexOf('#');
            if (hashPos >= 0) rest = rest.Substring(0, hashPos);

            var p = new FullProxyParams { Proto = scheme };

            if (scheme == "vmess" && !rest.Contains('@'))
            {
                string jsonStr = DecodeBase64Utf8(rest);
                if (!string.IsNullOrEmpty(jsonStr) && jsonStr.TrimStart().StartsWith("{"))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(jsonStr);
                        var r = doc.RootElement;
                        if (r.TryGetProperty("add", out var add)) p.Addr = add.ToString().Trim();
                        if (r.TryGetProperty("port", out var prt) && int.TryParse(prt.ToString(), out int iPort)) p.Port = iPort;
                        if (r.TryGetProperty("id", out var id)) p.Uuid = id.ToString().Trim();
                        if (r.TryGetProperty("aid", out var aid) && int.TryParse(aid.ToString(), out int iAid)) p.Aid = iAid;
                        if (r.TryGetProperty("net", out var net)) p.Net = opts.Normalize(net.ToString());
                        if (r.TryGetProperty("type", out var tp)) p.Mode = tp.ToString().Trim();
                        if (r.TryGetProperty("host", out var hst)) p.Host = hst.ToString().Trim();
                        if (r.TryGetProperty("path", out var pth)) p.Path = pth.ToString();
                        if (r.TryGetProperty("tls", out var tls)) p.Security = tls.ToString().Trim().Equals("tls", StringComparison.OrdinalIgnoreCase) ? "tls" : "none";
                        if (r.TryGetProperty("sni", out var sni)) p.Sni = sni.ToString().Trim();
                        if (r.TryGetProperty("fp", out var fp) && !string.IsNullOrWhiteSpace(fp.ToString())) p.Fp = fp.ToString().Trim();
                        if (r.TryGetProperty("alpn", out var alpn)) p.Alpn = alpn.ToString().Trim();
                        if (r.TryGetProperty("allowInsecure", out var ins) &&
                            (ins.ValueKind == JsonValueKind.True || ins.ToString() == "1" || ins.ToString().Equals("true", StringComparison.OrdinalIgnoreCase)))
                            p.Insecure = true;

                        if (p.Sni == "" && p.Host != "") p.Sni = p.Host;
                        if (p.Sni == "") p.Sni = p.Addr;

                        if (opts.HiddifyCompatTls && p.Security == "tls")
                        {
                            if (string.IsNullOrWhiteSpace(p.Alpn) && p.Net == "tcp")
                                p.Alpn = "h2,http/1.1";
                        }
                        return p;
                    }
                    catch { return null; }
                }
            }

            int qPos = rest.IndexOf('?');
            string query = "";
            if (qPos >= 0)
            {
                query = rest.Substring(qPos + 1);
                rest = rest.Substring(0, qPos);
            }

            int atPos = rest.LastIndexOf('@');
            string userInfo = atPos >= 0 ? rest.Substring(0, atPos) : "";
            string hostPort = atPos >= 0 ? rest.Substring(atPos + 1) : rest;

            var m6 = Regex.Match(hostPort, @"^\[([^\]]+)\]:(\d+)$");
            var m4 = Regex.Match(hostPort, @"^([^:]+):(\d+)$");
            if (m6.Success) { p.Addr = m6.Groups[1].Value; p.Port = int.Parse(m6.Groups[2].Value); }
            else if (m4.Success) { p.Addr = m4.Groups[1].Value; p.Port = int.Parse(m4.Groups[2].Value); }
            else { p.Addr = hostPort; }

            if (scheme == "vless") p.Uuid = UrlDecode(userInfo);
            else if (scheme == "trojan" || scheme == "hy2") p.Password = UrlDecode(userInfo);
            else if (scheme == "tuic")
            {
                int cPos = userInfo.IndexOf(':');
                if (cPos >= 0) { p.Uuid = UrlDecode(userInfo.Substring(0, cPos)); p.Password = UrlDecode(userInfo.Substring(cPos + 1)); }
                else p.Uuid = UrlDecode(userInfo);
            }
            else if (scheme == "ss")
            {
                string decUser = userInfo;
                if (!userInfo.Contains(':'))
                {
                    string tryDec = DecodeBase64Utf8(userInfo);
                    if (tryDec.Contains(':')) decUser = tryDec;
                }
                int cPos = decUser.IndexOf(':');
                if (cPos >= 0) { p.Method = decUser.Substring(0, cPos); p.Password = decUser.Substring(cPos + 1); }
            }
            else if (scheme == "wireguard") p.WgPrivKey = UrlDecode(userInfo);

            if (!string.IsNullOrEmpty(query))
            {
                foreach (var field in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = field.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = field.Substring(0, eq).Trim().ToLowerInvariant();
                    string v = UrlDecode(field.Substring(eq + 1));
                    if (string.IsNullOrEmpty(v)) continue;

                    switch (k)
                    {
                        case "type": p.Net = opts.Normalize(v); break;
                        case "security": p.Security = v.ToLowerInvariant(); break;
                        case "sni": case "servername": p.Sni = v; break;
                        case "host": p.Host = v; break;
                        case "path": p.Path = v; break;
                        case "servicename": p.ServiceName = v; break;
                        case "mode": p.Mode = v; break;
                        case "flow": p.Flow = v; break;
                        case "fp": p.Fp = v; break;
                        case "pbk": p.Pbk = v; break;
                        case "sid": p.Sid = v; break;
                        case "spx": p.Spx = v; break;
                        case "alpn": p.Alpn = v; break;
                        case "extra": p.Extra = v; break;
                        case "pcs": p.PinnedCertSha256 = v; break;
                        case "vcn": p.VerifyPeerCertByName = v; break;
                        case "encryption": p.Encryption = v; break;
                        case "packetencoding": p.PacketEncoding = v; break;
                        case "obfs": p.Obfs = v; break;
                        case "obfs-password": p.ObfsPassword = v; break;
                        case "congestion_control": p.Congestion = v; break;
                        case "udp_relay_mode": p.UdpRelayMode = v; break;
                        case "publickey": p.WgPubKey = v; break;
                        case "reserved": p.WgReserved = v; break;
                        case "address": p.WgAddress = v; break;
                        case "mtu": if (int.TryParse(v, out int mVal)) p.Mtu = mVal; break;
                        case "insecure":
                        case "allowinsecure":
                            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) p.Insecure = true;
                            break;
                        case "fragment":
                            {
                                p.TlsFragment = true;
                                var fParts = v.Split(',', StringSplitOptions.RemoveEmptyEntries);
                                if (fParts.Length >= 1) p.FragmentLength = fParts[0].Trim();
                                if (fParts.Length >= 2) p.FragmentInterval = fParts[1].Trim();
                                break;
                            }
                        case "recordfrag":
                            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) p.TlsRecordFragment = true;
                            break;
                        case "mux":
                            p.MuxProtocol = v.ToLowerInvariant();
                            break;
                        case "muxstreams":
                            if (int.TryParse(v, out int msVal)) p.MuxMaxStreams = msVal;
                            break;
                        case "brutal":
                            if (int.TryParse(v, out int brVal) && brVal > 0) { p.BrutalEnable = true; p.BrutalSpeedMbps = brVal; }
                            break;
                        case "ech":
                            if (v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase)) p.EchEnable = true;
                            else if (v != "0" && !v.Equals("false", StringComparison.OrdinalIgnoreCase)) { p.EchEnable = true; p.EchConfig = v; }
                            break;
                        case "echconfig":
                            p.EchEnable = true;
                            p.EchConfig = v;
                            break;
                        case "core":
                            {
                                string cLow = v.ToLowerInvariant();
                                if (cLow == "xray" || cLow == "sing-box" || cLow == "singbox")
                                    p.CoreType = cLow == "singbox" ? "sing-box" : cLow;
                                break;
                            }
                        case "mldsa65verify":
                            p.Mldsa65Verify = v;
                            break;
                    }
                }
            }

            if (p.Sni == "" && p.Host != "") p.Sni = p.Host;
            if (p.Sni == "") p.Sni = p.Addr;

            if (opts.HiddifyCompatTls && p.Security == "tls")
            {
                if (string.IsNullOrWhiteSpace(p.Alpn) && (p.Net == "tcp" || p.Net == "http"))
                    p.Alpn = "h2,http/1.1";
            }
            return p;
        }
    }

    // ==========================================================================
    // НАТИВНЫЕ ГЕНЕРАТОРЫ JSON-КОНФИГУРАЦИЙ ДЛЯ XRAY И SING-BOX
    // ==========================================================================
    public static class CoreConfigBuilder
    {
        private static readonly TransportNormalizationOptions DefaultTransportOpts = new();

        private static readonly JsonSerializerOptions JsonOpts = new()
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public static string ChooseEngineForServer(FullProxyParams p, string xrayPath, string singBoxPath, bool forceTun = false)
        {
            string proto = p.Proto.ToLowerInvariant();
            bool hasXray = !string.IsNullOrEmpty(xrayPath) && File.Exists(xrayPath);
            bool hasSb = !string.IsNullOrEmpty(singBoxPath) && File.Exists(singBoxPath);

            if (!forceTun && !string.IsNullOrEmpty(p.CoreType))
            {
                if (p.CoreType == "xray" && hasXray) return "xray";
                if (p.CoreType == "sing-box" && hasSb) return "sing-box";
            }

            bool isXhttp = p.Net == "xhttp" || p.Net == "splithttp";
            bool hasVlessEncryption = proto == "vless" && !string.IsNullOrEmpty(p.Encryption) && p.Encryption != "none";
            bool isUnencryptedVless = proto == "vless" &&
                                      (string.IsNullOrEmpty(p.Security) || p.Security == "none") &&
                                      !hasVlessEncryption;
            bool isUnencryptedTrojan = proto == "trojan" &&
                                       (string.IsNullOrEmpty(p.Security) || p.Security == "none");

            if (isXhttp && !forceTun && hasXray)
                return "xray";

            if (!hasVlessEncryption && (forceTun || (!isXhttp && (p.Insecure || isUnencryptedVless || isUnencryptedTrojan || proto is "hy2" or "hysteria2" or "tuic" or "wg" or "wireguard"))))
            {
                if (hasSb) return "sing-box";
                return hasXray ? "xray" : "";
            }
            if (hasXray) return "xray";
            return hasSb ? "sing-box" : "";
        }

        public static Dictionary<string, object?>? BuildXrayOutbound(

            FullProxyParams p, string tagName = "proxy", TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            var outbound = new Dictionary<string, object?> { ["tag"] = tagName };

            switch (p.Proto)
            {
                case "vless":
                    {
                        var vlessSettings = new Dictionary<string, object?>
                        {
                            ["address"] = p.Addr,
                            ["port"] = p.Port,
                            ["id"] = p.Uuid,
                            ["encryption"] = string.IsNullOrEmpty(p.Encryption) ? "none" : p.Encryption
                        };
                        if (!string.IsNullOrEmpty(p.Flow)) vlessSettings["flow"] = p.Flow;

                        outbound["protocol"] = "vless";
                        outbound["settings"] = vlessSettings;
                        break;
                    }
                case "vmess":
                    outbound["protocol"] = "vmess";
                    outbound["settings"] = new
                    {
                        address = p.Addr,
                        port = p.Port,
                        id = p.Uuid,
                        alterId = p.Aid,
                        security = "auto"
                    };
                    break;

                case "trojan":
                    outbound["protocol"] = "trojan";
                    outbound["settings"] = new
                    {
                        address = p.Addr,
                        port = p.Port,
                        password = p.Password
                    };
                    break;

                case "ss":
                    outbound["protocol"] = "shadowsocks";
                    outbound["settings"] = new
                    {
                        address = p.Addr,
                        port = p.Port,
                        method = p.Method,
                        password = p.Password
                    };
                    break;

                default:
                    return null;
            }

            string netName = opts.Normalize(p.Net);
            var stream = new Dictionary<string, object?>
            {
                ["network"] = netName,
                ["security"] = p.Security
            };

            if (p.Security == "tls")
            {
                var tlsSet = new Dictionary<string, object?>
                {
                    ["serverName"] = p.Sni,
                    ["fingerprint"] = p.Fp
                };
                if (!string.IsNullOrEmpty(p.PinnedCertSha256))
                {
                    string pcsVal = p.PinnedCertSha256.Trim();
                    // Xray требует SHA-256 в формате HEX (64 символа), а Hiddify отдаёт Base64 (44 символа)
                    if (!Regex.IsMatch(pcsVal, @"^[0-9a-fA-F]{64}$"))
                    {
                        try
                        {
                            byte[] shaBytes = Convert.FromBase64String(pcsVal);
                            if (shaBytes.Length == 32)
                                pcsVal = Convert.ToHexString(shaBytes).ToLowerInvariant();
                        }
                        catch { }
                    }
                    tlsSet["pinnedPeerCertSha256"] = pcsVal;
                }
                else if (!string.IsNullOrEmpty(p.VerifyPeerCertByName))
                {
                    tlsSet["verifyPeerCertByName"] = p.VerifyPeerCertByName;
                }
                else if (p.Insecure && !string.IsNullOrEmpty(p.Host) && !p.Host.Equals(p.Sni, StringComparison.OrdinalIgnoreCase))
                {
                    if (p.Host.EndsWith(".ssl.fastly.net", StringComparison.OrdinalIgnoreCase))
                        tlsSet["verifyPeerCertByName"] = "default.ssl.fastly.net,*.fastly.com";
                    else
                        tlsSet["verifyPeerCertByName"] = p.Host;
                }

                var alpnList = ParseCsvList(p.Alpn);
                if (netName == "xhttp" && alpnList.Count > 1)
                {
                    // Fastly и Cloudflare CDN для xhttp требуют чистый HTTP/2 (без http/1.1)
                    alpnList = new List<string> { "h2" };
                }
                if (alpnList.Count > 0)
                {
                    tlsSet["alpn"] = alpnList;
                }
                if (p.EchEnable && !string.IsNullOrWhiteSpace(p.EchConfig))
                {
                    tlsSet["echConfigList"] = p.EchConfig;
                }
                stream["tlsSettings"] = tlsSet;
            }
            else if (p.Security == "reality")
            {
                var realSet = new Dictionary<string, object?>
                {
                    ["serverName"] = p.Sni,
                    ["fingerprint"] = p.Fp,
                    ["publicKey"] = p.Pbk,
                    ["shortId"] = p.Sid,
                    ["spiderX"] = p.Spx
                };
                if (!string.IsNullOrWhiteSpace(p.Mldsa65Verify))
                    realSet["mldsa65Verify"] = p.Mldsa65Verify;

                stream["realitySettings"] = realSet;
            }

            switch (netName)
            {
                case "ws":
                    {
                        var ws = new Dictionary<string, object?> { ["path"] = p.Path };
                        if (!string.IsNullOrEmpty(p.Host))
                            ws["headers"] = new Dictionary<string, string> { ["Host"] = p.Host };
                        stream["wsSettings"] = ws;
                        break;
                    }
                case "grpc":
                    stream["grpcSettings"] = new
                    {
                        serviceName = p.ServiceName,
                        multiMode = p.Mode == "multi"
                    };
                    break;

                case "xhttp":
                    {
                        var xhttp = new Dictionary<string, object?>
                        {
                            ["path"] = p.Path,
                            ["mode"] = p.Mode
                        };
                        if (!string.IsNullOrEmpty(p.Host)) xhttp["host"] = p.Host;
                        if (!string.IsNullOrEmpty(p.Extra) && p.Extra.TrimStart().StartsWith("{"))
                        {
                            try
                            {
                                string cleanExtra = p.Extra.Trim();
                                using var doc = JsonDocument.Parse(cleanExtra);
                                xhttp["extra"] = doc.RootElement.Clone();
                            }
                            catch { }
                        }
                        stream["xhttpSettings"] = xhttp;
                        break;
                    }
                case "httpupgrade":
                    {
                        var hu = new Dictionary<string, object?> { ["path"] = p.Path };
                        if (!string.IsNullOrEmpty(p.Host)) hu["host"] = p.Host;
                        stream["httpupgradeSettings"] = hu;
                        break;
                    }
            }

            if (!string.IsNullOrEmpty(p.MuxProtocol) && p.MuxProtocol != "off" && p.Net != "xhttp" && p.Net != "grpc")
            {
                outbound["mux"] = new
                {
                    enabled = true,
                    concurrency = Math.Clamp(p.MuxMaxStreams, 1, 128),
                    xudpConcurrency = 16,
                    xudpProxyUDP443 = "reject"
                };
            }

            outbound["streamSettings"] = stream;
            return outbound;
        }

        public static string BuildXrayConfigJson(
            FullProxyParams p, int localPort, string xrayPath, bool bypassRu,
            string dnsRemoteUrl = "https://1.1.1.1/dns-query",
            List<DomainRouteItem>? routeItems = null, bool isTest = false,
            TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            var mainOut = BuildXrayOutbound(p, "proxy", opts);
            if (mainOut == null) return "";

            string xrayDir = Path.GetDirectoryName(xrayPath) ?? "";
            string geoipF = Path.Combine(xrayDir, "geoip.dat");
            string geositeF = Path.Combine(xrayDir, "geosite.dat");

            var outbounds = new List<object> { mainOut };
            var rules = new List<object>();

            if (!isTest && routeItems != null)
            {
                for (int i = 0; i < routeItems.Count; i++)
                {
                    var item = routeItems[i];
                    string rTag = $"route_{i + 1}";
                    var rOut = BuildXrayOutbound(item.Params, rTag, opts);
                    if (rOut == null && item.BridgePort > 0)
                    {
                        rOut = new Dictionary<string, object?>
                        {
                            ["tag"] = rTag,
                            ["protocol"] = "socks",
                            ["settings"] = new
                            {
                                address = "127.0.0.1",
                                port = item.BridgePort
                            }
                        };
                    }
                    if (rOut != null && item.Domains.Count > 0)
                    {
                        outbounds.Add(rOut);
                        rules.Add(new { type = "field", domain = item.Domains, outboundTag = rTag });
                    }
                }
            }

            string normNetForFrag = opts.Normalize(p.Net);
            if (p.TlsFragment && normNetForFrag != "xhttp")
            {
                if (mainOut.TryGetValue("streamSettings", out var ssObj) && ssObj is Dictionary<string, object?> streamDict)
                {
                    streamDict["sockopt"] = new Dictionary<string, object?>
                    {
                        ["dialerProxy"] = "fragment-out"
                    };
                }

                outbounds.Add(new
                {
                    tag = "fragment-out",
                    protocol = "freedom",
                    settings = new
                    {
                        fragment = new
                        {
                            packets = "tlshello",
                            length = string.IsNullOrWhiteSpace(p.FragmentLength) ? "10-30" : p.FragmentLength,
                            interval = string.IsNullOrWhiteSpace(p.FragmentInterval) ? "10-20" : p.FragmentInterval
                        }
                    }
                });
            }

            outbounds.Add(new { tag = "direct", protocol = "freedom" });
            outbounds.Add(new
            {
                tag = "block",
                protocol = "freedom",
                settings = new
                {
                    firewall = new[]
                    {
                        new { action = "block" }
                    }
                }
            });

            if (!isTest && bypassRu)
            {
                rules.Add(new
                {
                    type = "field",
                    ip = new[] { "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7", "fe80::/10" },
                    outboundTag = "direct"
                });
                if (File.Exists(geositeF) && new FileInfo(geositeF).Length > 3000000)
                {
                    rules.Add(new { type = "field", domain = new[] { "geosite:category-ads-all" }, outboundTag = "block" });
                    rules.Add(new { type = "field", domain = new[] { "geosite:category-ru" }, outboundTag = "direct" });
                }
                if (File.Exists(geoipF) && new FileInfo(geoipF).Length > 3000000)
                {
                    rules.Add(new { type = "field", ip = new[] { "geoip:ru" }, outboundTag = "direct" });
                }
            }

            rules.Add(new { type = "field", network = "tcp,udp", outboundTag = "proxy" });

            var xrayDnsServers = new List<object> { "localhost", "8.8.8.8" };
            var dnsList = ParseCsvList(dnsRemoteUrl.Replace('|', ','));
            foreach (var d in dnsList)
            {
                xrayDnsServers.Add(d.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    ? "https+local://" + d["https://".Length..]
                    : d);
            }

            var root = new
            {
                log = new { loglevel = "warning" },
                dns = new
                {
                    servers = xrayDnsServers
                },
                inbounds = new object[]
                {
                    new
                    {
                        tag = "socks-in",
                        port = localPort,
                        listen = "127.0.0.1",
                        protocol = "socks",
                        settings = new { auth = "noauth", udp = true },
                        sniffing = new { enabled = true, destOverride = new[] { "http", "tls", "quic" } }
                    },
                    new
                    {
                        tag = "http-in",
                        port = localPort + 10000,
                        listen = "127.0.0.1",
                        protocol = "http",
                        sniffing = new { enabled = true, destOverride = new[] { "http", "tls", "quic" } }
                    }
                },
                outbounds,
                routing = new
                {
                    domainStrategy = bypassRu ? "IPIfNonMatch" : "AsIs",
                    rules
                }
            };

            return JsonSerializer.Serialize(root, JsonOpts);
        }

        public static Dictionary<string, object?>? BuildSingBoxOutbound(
            FullProxyParams p, string tagName = "proxy", TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            switch (p.Proto)
            {
                case "vless":
                    {
                        var d = new Dictionary<string, object?>
                        {
                            ["type"] = "vless",
                            ["tag"] = tagName,
                            ["server"] = p.Addr,
                            ["server_port"] = p.Port,
                            ["uuid"] = p.Uuid
                        };
                        if (!string.IsNullOrEmpty(p.Flow))
                            d["flow"] = p.Flow;
                        else
                            d["packet_encoding"] = string.IsNullOrEmpty(p.PacketEncoding) ? "xudp" : p.PacketEncoding;

                        AddSingBoxTlsAndTransport(d, p, opts);
                        return d;
                    }
                case "vmess":
                    {
                        var d = new Dictionary<string, object?>
                        {
                            ["type"] = "vmess",
                            ["tag"] = tagName,
                            ["server"] = p.Addr,
                            ["server_port"] = p.Port,
                            ["uuid"] = p.Uuid,
                            ["security"] = "auto",
                            ["alter_id"] = p.Aid
                        };
                        AddSingBoxTlsAndTransport(d, p, opts);
                        return d;
                    }
                case "trojan":
                    {
                        var d = new Dictionary<string, object?>
                        {
                            ["type"] = "trojan",
                            ["tag"] = tagName,
                            ["server"] = p.Addr,
                            ["server_port"] = p.Port,
                            ["password"] = p.Password
                        };
                        AddSingBoxTlsAndTransport(d, p, opts);
                        return d;
                    }
                case "ss":
                    return new Dictionary<string, object?>
                    {
                        ["type"] = "shadowsocks",
                        ["tag"] = tagName,
                        ["server"] = p.Addr,
                        ["server_port"] = p.Port,
                        ["method"] = p.Method,
                        ["password"] = p.Password
                    };

                case "hy2":
                    {
                        string sniVal = !string.IsNullOrEmpty(p.Sni) ? p.Sni : p.Addr;
                        var alpn = ParseCsvList(p.Alpn);
                        if (alpn.Count == 0) alpn.Add("h3");

                        var d = new Dictionary<string, object?>
                        {
                            ["type"] = "hysteria2",
                            ["tag"] = tagName,
                            ["server"] = p.Addr,
                            ["server_port"] = p.Port,
                            ["password"] = p.Password,
                            ["tls"] = new
                            {
                                enabled = true,
                                server_name = sniVal,
                                insecure = p.Insecure,
                                alpn
                            }
                        };
                        if (!string.IsNullOrEmpty(p.Obfs) && p.Obfs != "none")
                            d["obfs"] = new { type = p.Obfs, password = p.ObfsPassword };
                        return d;
                    }
                case "tuic":
                    {
                        string sniVal = !string.IsNullOrEmpty(p.Sni) ? p.Sni : p.Addr;
                        var alpn = ParseCsvList(p.Alpn);
                        if (alpn.Count == 0) alpn.Add("h3");

                        return new Dictionary<string, object?>
                        {
                            ["type"] = "tuic",
                            ["tag"] = tagName,
                            ["server"] = p.Addr,
                            ["server_port"] = p.Port,
                            ["uuid"] = p.Uuid,
                            ["password"] = p.Password,
                            ["congestion_control"] = string.IsNullOrEmpty(p.Congestion) ? "bbr" : p.Congestion,
                            ["udp_relay_mode"] = string.IsNullOrEmpty(p.UdpRelayMode) ? "native" : p.UdpRelayMode,
                            ["tls"] = new
                            {
                                enabled = true,
                                server_name = sniVal,
                                insecure = p.Insecure,
                                alpn
                            }
                        };
                    }
                case "wireguard":
                    {
                        var addrs = ParseCsvList(string.IsNullOrEmpty(p.WgAddress) ? "10.0.0.2/32" : p.WgAddress);
                        int mtuVal = (p.Mtu >= 576 && p.Mtu <= 9000) ? p.Mtu : 1408;

                        var d = new Dictionary<string, object?>
                        {
                            ["type"] = "wireguard",
                            ["tag"] = tagName,
                            ["server"] = p.Addr,
                            ["server_port"] = p.Port,
                            ["local_address"] = addrs,
                            ["private_key"] = p.WgPrivKey,
                            ["peer_public_key"] = p.WgPubKey,
                            ["mtu"] = mtuVal
                        };

                        if (!string.IsNullOrEmpty(p.WgReserved))
                        {
                            var resNums = new List<int>();
                            foreach (var s in p.WgReserved.Split(',', StringSplitOptions.RemoveEmptyEntries))
                                if (int.TryParse(s.Trim(), out int n)) resNums.Add(n);
                            if (resNums.Count > 0) d["reserved"] = resNums;
                        }
                        return d;
                    }
                default:
                    return null;
            }
        }

        private static void AddSingBoxTlsAndTransport(
            Dictionary<string, object?> d, FullProxyParams p, TransportNormalizationOptions opts)
        {
            if (p.Security == "tls" || p.Security == "reality")
            {
                string sniVal = !string.IsNullOrEmpty(p.Sni) ? p.Sni : p.Addr;
                string fpVal = !string.IsNullOrEmpty(p.Fp) ? p.Fp : "chrome";
                var tls = new Dictionary<string, object?>
                {
                    ["enabled"] = true,
                    ["server_name"] = sniVal,
                    ["utls"] = new { enabled = true, fingerprint = fpVal }
                };

                if (p.Security == "reality")
                {
                    tls["insecure"] = false;
                    tls["reality"] = new
                    {
                        enabled = true,
                        public_key = p.Pbk,
                        short_id = p.Sid
                    };
                }
                else
                {
                    tls["insecure"] = p.Insecure;
                    var alpn = ParseCsvList(p.Alpn);
                    if (alpn.Count > 0) tls["alpn"] = alpn;
                }
                if (p.TlsFragment)
                    tls["fragment"] = true;
                if (p.TlsRecordFragment)
                    tls["record_fragment"] = true;

                if (p.EchEnable)
                {
                    var echObj = new Dictionary<string, object?> { ["enabled"] = true };
                    if (!string.IsNullOrWhiteSpace(p.EchConfig))
                    {
                        var cfgLines = p.EchConfig.Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
                        if (cfgLines.Length > 0)
                            echObj["config"] = cfgLines;
                    }
                    tls["ech"] = echObj;
                }

                d["tls"] = tls;
            }

            if (!string.IsNullOrEmpty(p.MuxProtocol) && p.MuxProtocol != "off" && p.Net != "xhttp" && p.Net != "grpc")
            {
                var muxObj = new Dictionary<string, object?>
                {
                    ["enabled"] = true,
                    ["protocol"] = p.MuxProtocol,
                    ["max_connections"] = 1,
                    ["min_streams"] = Math.Clamp(p.MuxMaxStreams, 1, 64)
                };
                if (p.BrutalEnable && p.BrutalSpeedMbps > 0)
                {
                    muxObj["brutal"] = new
                    {
                        enabled = true,
                        up_mbps = p.BrutalSpeedMbps,
                        down_mbps = p.BrutalSpeedMbps
                    };
                }
                d["multiplex"] = muxObj;
            }

            string netName = opts.Normalize(p.Net);
            switch (netName)
            {
                case "ws":
                    {
                        var tr = new Dictionary<string, object?> { ["type"] = "ws", ["path"] = p.Path };
                        if (!string.IsNullOrEmpty(p.Host))
                            tr["headers"] = new Dictionary<string, string> { ["Host"] = p.Host };
                        d["transport"] = tr;
                        break;
                    }
                case "grpc":
                    d["transport"] = new { type = "grpc", service_name = p.ServiceName };
                    break;

                case "httpupgrade":
                    {
                        var tr = new Dictionary<string, object?> { ["type"] = "httpupgrade", ["path"] = p.Path };
                        if (!string.IsNullOrEmpty(p.Host)) tr["host"] = p.Host;
                        d["transport"] = tr;
                        break;
                    }
                case "xhttp":
                case "http":
                    {
                        var tr = new Dictionary<string, object?>
                        {
                            ["type"] = "http",
                            ["path"] = string.IsNullOrEmpty(p.Path) ? "/" : p.Path
                        };
                        if (!string.IsNullOrEmpty(p.Host)) tr["host"] = new[] { p.Host };
                        if (netName == "xhttp") tr["method"] = "POST";
                        d["transport"] = tr;
                        break;
                    }
            }
        }

        public static string BuildSingBoxConfigJson(
            FullProxyParams p, int localPort, string singBoxPath, string dnsRemoteUrl,
            bool bypassRu, bool enableTun = false, List<DomainRouteItem>? routeItems = null,
            bool isTest = false, TransportNormalizationOptions? opts = null)
        {
            opts ??= DefaultTransportOpts;
            var mainOut = BuildSingBoxOutbound(p, "proxy", opts);
            if (mainOut == null) return "";

            string sbDir = Path.GetDirectoryName(singBoxPath) ?? "";
            string ruleDir = Path.Combine(sbDir, "rule-set");
            string fGeoipRu = Path.Combine(ruleDir, "geoip-ru.srs");
            string fGeositeRu = Path.Combine(ruleDir, "geosite-ru.srs");
            string fAds = Path.Combine(ruleDir, "geosite-category-ads-all.srs");

            bool hasGeoipRu = (!isTest && bypassRu) && File.Exists(fGeoipRu) && new FileInfo(fGeoipRu).Length > 1024;
            bool hasGeositeRu = (!isTest && bypassRu) && File.Exists(fGeositeRu) && new FileInfo(fGeositeRu).Length > 1024;
            bool hasAds = (!isTest && bypassRu) && File.Exists(fAds) && new FileInfo(fAds).Length > 1024;

            var outbounds = new List<object> { mainOut };
            var rules = new List<object>
            {
                new { action = "sniff" },
                new { protocol = "dns", action = "hijack-dns" }
            };

            if (!isTest && routeItems != null)
            {
                for (int i = 0; i < routeItems.Count; i++)
                {
                    var item = routeItems[i];
                    string rTag = $"route_{i + 1}";
                    var rOut = BuildSingBoxOutbound(item.Params, rTag, opts);
                    if (rOut != null && item.Domains.Count > 0)
                    {
                        outbounds.Add(rOut);
                        rules.Add(new { domain_suffix = item.Domains, outbound = rTag });
                    }
                }
            }

            outbounds.Add(new { type = "direct", tag = "direct" });

            if (!isTest && bypassRu)
            {
                rules.Add(new
                {
                    ip_cidr = new[] { "127.0.0.0/8", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7", "fe80::/10" },
                    outbound = "direct"
                });
            }

            var ruleSets = new List<object>();
            if (hasAds)
            {
                rules.Add(new { rule_set = new[] { "geosite-ads" }, action = "reject" });
                ruleSets.Add(new { tag = "geosite-ads", type = "local", format = "binary", path = fAds });
            }
            if (hasGeositeRu)
            {
                rules.Add(new { rule_set = new[] { "geosite-ru" }, outbound = "direct" });
                ruleSets.Add(new { tag = "geosite-ru", type = "local", format = "binary", path = fGeositeRu });
            }
            if (hasGeoipRu)
            {
                rules.Add(new { rule_set = new[] { "geoip-ru" }, outbound = "direct" });
                ruleSets.Add(new { tag = "geoip-ru", type = "local", format = "binary", path = fGeoipRu });
            }

            var inbounds = new List<object>();
            if (enableTun)
            {
                int tunMtu = (p.Mtu >= 576 && p.Mtu <= 9000) ? p.Mtu : 1400;
                inbounds.Add(new
                {
                    type = "tun",
                    tag = "tun-in",
                    interface_name = "SingBoxTun",
                    address = new[] { "172.19.0.1/30" },
                    mtu = tunMtu,
                    auto_route = true,
                    strict_route = true,
                    stack = "mixed"
                });
            }
            inbounds.Add(new
            {
                type = "mixed",
                tag = "mixed-in",
                listen = "127.0.0.1",
                listen_port = localPort
            });

            string dnsHost = "9.9.9.9";
            int dnsPort = 443;
            string dnsPath = "/dns-query";
            string firstDns = ParseCsvList(dnsRemoteUrl.Replace('|', ',')).FirstOrDefault() ?? "";
            if (Uri.TryCreate(firstDns, UriKind.Absolute, out var dUri))
            {
                dnsHost = dUri.Host;
                if (dUri.Port > 0) dnsPort = dUri.Port;
                if (!string.IsNullOrEmpty(dUri.AbsolutePath)) dnsPath = dUri.AbsolutePath;
            }

            var dnsRules = new List<object>();
            if (hasGeositeRu)
                dnsRules.Add(new { rule_set = new[] { "geosite-ru" }, server = "dns-local" });

            var routeObj = new Dictionary<string, object?>
            {
                ["auto_detect_interface"] = true,
                ["default_domain_resolver"] = "dns-local",
                ["final"] = "proxy",
                ["rules"] = rules
            };
            if (ruleSets.Count > 0) routeObj["rule_set"] = ruleSets;

            var root = new
            {
                log = new { level = "warn" },
                dns = new
                {
                    servers = new object[]
                    {
                        new { tag = "dns-remote", type = "https", server = dnsHost, server_port = dnsPort, path = dnsPath, detour = "proxy" },
                        new { tag = "dns-local", type = "udp", server = "8.8.8.8" }
                    },
                    rules = dnsRules,
                    strategy = "ipv4_only",
                    final = "dns-remote"
                },
                inbounds,
                outbounds,
                route = routeObj
            };

            return JsonSerializer.Serialize(root, JsonOpts);
        }

        private static List<string> ParseCsvList(string csv)
        {
            if (string.IsNullOrWhiteSpace(csv)) return new List<string>();
            return csv.Split(',', StringSplitOptions.RemoveEmptyEntries)
                      .Select(x => x.Trim())
                      .Where(x => x.Length > 0)
                      .ToList();
        }
    }
}
