using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HiddifyMulti
{
    public static class HiddifyDbImporter
    {
        public static (List<string> Links, int AliveInDb, int MatchedOrig) ExtractAliveLinks(
            string clashDbPath,
            string currentConfigPath,
            string? origFilePath = null,
            int maxLinks = 50)
        {
            if (!File.Exists(clashDbPath))
                throw new FileNotFoundException("Файл clash.db не найден.", clashDbPath);
            if (!File.Exists(currentConfigPath))
                throw new FileNotFoundException("Файл current-config.json не найден.", currentConfigPath);

            // 1. Безопасно читаем clash.db через временную копию (не мешаем работающему Hiddify)
            string tmpDb = Path.Combine(Path.GetTempPath(), $"hm_clash_{Guid.NewGuid():N}.db");
            string dbText;
            try
            {
                File.Copy(clashDbPath, tmpDb, true);
                byte[] raw = File.ReadAllBytes(tmpDb);
                for (int i = 0; i < raw.Length; i++)
                {
                    if (raw[i] < 32) raw[i] = 10; // Заменяем управляющие байты bbolt на \n
                }
                dbText = Encoding.UTF8.GetString(raw);
            }
            finally
            {
                try { if (File.Exists(tmpDb)) File.Delete(tmpDb); } catch { }
            }

            // 2. Собираем актуальные пинги из outbound_monitoring_history
            var latestState = new Dictionary<string, (string Time, int Delay, int LastGood)>(StringComparer.Ordinal);
            var rxEntry = new Regex(@"""([^""\{\}\r\n]+)""\s*:\s*\{([^\r\n\}]+(?:\{[^\r\n\}]*\}[^\r\n\}]*)*)\}", RegexOptions.Compiled);
            var rxTime = new Regex(@"""time""\s*:\s*""([^""]+)""", RegexOptions.Compiled);
            var rxDelay = new Regex(@"""delay""\s*:\s*(\d+)", RegexOptions.Compiled);
            var rxLastGood = new Regex(@"""last_good""\s*:\s*(\d+)", RegexOptions.Compiled);

            foreach (Match m in rxEntry.Matches(dbText))
            {
                string tag = m.Groups[1].Value;
                if (tag is "direct" or "direct-fragment" or "balance" or "lowest" or "select" || tag.Contains("§hide§"))
                    continue;

                string body = m.Groups[2].Value;
                var tm = rxTime.Match(body);
                if (!tm.Success) continue;

                string tStr = tm.Groups[1].Value;
                int delay = rxDelay.Match(body) is { Success: true } dm ? int.Parse(dm.Groups[1].Value) : 65535;
                int lastGood = rxLastGood.Match(body) is { Success: true } lgm ? int.Parse(lgm.Groups[1].Value) : 0;

                if (!latestState.TryGetValue(tag, out var prev) || string.CompareOrdinal(tStr, prev.Time) > 0)
                {
                    latestState[tag] = (tStr, delay, lastGood);
                }
            }

            var aliveSorted = latestState
                .Where(kv => (kv.Value.Delay > 0 && kv.Value.Delay < 65535) || (kv.Value.LastGood > 0 && kv.Value.LastGood < 65535))
                .OrderBy(kv => (kv.Value.Delay > 0 && kv.Value.Delay < 65535) ? 0 : 1)
                .ThenBy(kv => (kv.Value.Delay > 0 && kv.Value.Delay < 65535) ? kv.Value.Delay : kv.Value.LastGood)
                .ToList();

            int aliveCount = aliveSorted.Count;
            var targetTags = new HashSet<string>(aliveSorted.Take(maxLinks).Select(kv => kv.Key), StringComparer.Ordinal);
            if (targetTags.Count == 0)
                return (new List<string>(), 0, 0);

            // 3. Загружаем оригинальные ссылки из origFilePath (если указан) для 100% сохранения всех параметров
            var origLinks = new List<string>();
            if (!string.IsNullOrEmpty(origFilePath) && File.Exists(origFilePath))
            {
                string rawOrig = File.ReadAllText(origFilePath, Encoding.UTF8).Trim();
                if (!rawOrig.Contains("://") && Regex.IsMatch(rawOrig, @"^[A-Za-z0-9+/=\r\n]+$"))
                {
                    string dec = ProxyUriParser.DecodeBase64Utf8(Regex.Replace(rawOrig, @"\s+", ""));
                    if (dec.Contains("://")) rawOrig = dec;
                }
                foreach (var line in rawOrig.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string clean = ProxyUriParser.CleanUri(line);
                    if (clean.Contains("://")) origLinks.Add(clean);
                }
            }

            // 4. Парсим current-config.json через системный System.Text.Json (без потерь полей)
            var resultLinks = new List<string>();
            var usedOrigIndices = new HashSet<int>();
            int matchedOrigCount = 0;

            using var doc = JsonDocument.Parse(File.ReadAllText(currentConfigPath, Encoding.UTF8));
            if (!doc.RootElement.TryGetProperty("outbounds", out var outbounds) || outbounds.ValueKind != JsonValueKind.Array)
                return (resultLinks, aliveCount, 0);

            foreach (var item in outbounds.EnumerateArray())
            {
                if (resultLinks.Count >= maxLinks) break;
                if (!item.TryGetProperty("tag", out var tagEl)) continue;

                string tag = tagEl.GetString() ?? "";
                if (!targetTags.Contains(tag)) continue;

                string type = item.TryGetProperty("type", out var tpEl) ? (tpEl.GetString() ?? "").ToLowerInvariant() : "";
                if (type is not ("vless" or "trojan" or "vmess" or "shadowsocks" or "hysteria2")) continue;

                string server = item.TryGetProperty("server", out var srvEl) ? (srvEl.GetString() ?? "") : "";
                int port = item.TryGetProperty("server_port", out var prtEl) ? prtEl.GetInt32() : 0;
                string cred = item.TryGetProperty("uuid", out var uEl) ? (uEl.GetString() ?? "")
                            : (item.TryGetProperty("password", out var pEl) ? (pEl.GetString() ?? "") : "");

                // Ищем нетронутый оригинал в orig.txt по связке cred + server + port
                int bestIdx = -1;
                int bestScore = 0;
                for (int i = 0; i < origLinks.Count; i++)
                {
                    if (usedOrigIndices.Contains(i)) continue;
                    string oLine = origLinks[i];
                    if (!string.IsNullOrEmpty(cred) && oLine.Contains(cred, StringComparison.OrdinalIgnoreCase) &&
                        !string.IsNullOrEmpty(server) && oLine.Contains(server, StringComparison.OrdinalIgnoreCase))
                    {
                        int score = 10 + (oLine.Contains($":{port}") ? 5 : 0);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestIdx = i;
                        }
                    }
                }

                if (bestIdx >= 0)
                {
                    usedOrigIndices.Add(bestIdx);
                    resultLinks.Add(origLinks[bestIdx]);
                    matchedOrigCount++;
                    continue;
                }

                // Запасной вариант: полная сборка из JSON со всеми полями (включая xhttp extra, grpc, tls/reality)
                string built = BuildUriFromSingBoxJson(item, type, tag, server, port);
                if (!string.IsNullOrEmpty(built))
                    resultLinks.Add(built);
            }

            return (resultLinks, aliveCount, matchedOrigCount);
        }

        private static string BuildUriFromSingBoxJson(JsonElement item, string type, string tag, string server, int port)
        {
            if (string.IsNullOrEmpty(server) || port <= 0) return "";

            if (type == "shadowsocks")
            {
                string method = item.TryGetProperty("method", out var mEl) ? (mEl.GetString() ?? "") : "";
                string pass = item.TryGetProperty("password", out var ssPassEl) ? (ssPassEl.GetString() ?? "") : "";
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{method}:{pass}"));
                return $"ss://{b64}@{server}:{port}#{Uri.EscapeDataString(tag)}";
            }

            if (type == "hysteria2")
            {
                string pass = item.TryGetProperty("password", out var hyPassEl) ? (hyPassEl.GetString() ?? "") : "";
                string sni = "";
                if (item.TryGetProperty("tls", out var tlsEl) && tlsEl.TryGetProperty("server_name", out var sniEl))
                    sni = sniEl.GetString() ?? "";
                string q = "insecure=1" + (!string.IsNullOrEmpty(sni) ? $"&sni={Uri.EscapeDataString(sni)}" : "");
                return $"hysteria2://{Uri.EscapeDataString(pass)}@{server}:{port}?{q}#{Uri.EscapeDataString(tag)}";
            }

            if (type == "vmess")
            {
                string uuid = item.TryGetProperty("uuid", out var vmUuidEl) ? (vmUuidEl.GetString() ?? "") : "";
                int aid = item.TryGetProperty("alter_id", out var aEl) ? aEl.GetInt32() : 0;
                string net = "tcp", path = "/", host = "", tls = "", sni = "", fp = "chrome";

                if (item.TryGetProperty("transport", out var trEl))
                {
                    if (trEl.TryGetProperty("type", out var ntEl)) net = ntEl.GetString() ?? "tcp";
                    if (trEl.TryGetProperty("path", out var ptEl)) path = ptEl.GetString() ?? "/";
                    if (trEl.TryGetProperty("host", out var hEl)) host = hEl.ValueKind == JsonValueKind.Array ? (hEl.EnumerateArray().FirstOrDefault().GetString() ?? "") : (hEl.GetString() ?? "");
                }
                if (item.TryGetProperty("tls", out var tlsEl) && tlsEl.TryGetProperty("enabled", out var enEl) && enEl.GetBoolean())
                {
                    tls = "tls";
                    if (tlsEl.TryGetProperty("server_name", out var snEl)) sni = snEl.GetString() ?? "";
                    if (tlsEl.TryGetProperty("utls", out var utEl) && utEl.TryGetProperty("fingerprint", out var fpEl)) fp = fpEl.GetString() ?? "chrome";
                }

                var vmessObj = new
                {
                    v = "2", ps = tag, add = server, port = port.ToString(), id = uuid,
                    aid = aid.ToString(), scy = "auto", net, type = "none", host, path, tls, sni, fp
                };
                string b64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(vmessObj)));
                return $"vmess://{b64}";
            }

            // VLESS и Trojan
            string cred = type == "vless"
                ? (item.TryGetProperty("uuid", out var uEl) ? (uEl.GetString() ?? "") : "")
                : (item.TryGetProperty("password", out var pEl) ? (pEl.GetString() ?? "") : "");
            if (string.IsNullOrEmpty(cred)) return "";

            var qp = new List<string>();
            if (type == "vless")
            {
                string enc = item.TryGetProperty("encryption", out var encEl) ? (encEl.GetString() ?? "none") : "none";
                qp.Add($"encryption={Uri.EscapeDataString(enc)}");
                if (item.TryGetProperty("flow", out var flEl) && !string.IsNullOrEmpty(flEl.GetString()))
                    qp.Add($"flow={Uri.EscapeDataString(flEl.GetString()!)}");
            }

            if (item.TryGetProperty("tls", out var tlsObj) && tlsObj.TryGetProperty("enabled", out var tlsEn) && tlsEn.GetBoolean())
            {
                if (tlsObj.TryGetProperty("reality", out var realObj) && realObj.TryGetProperty("enabled", out var rEn) && rEn.GetBoolean())
                {
                    qp.Add("security=reality");
                    if (realObj.TryGetProperty("public_key", out var pbk)) qp.Add($"pbk={pbk.GetString()}");
                    if (realObj.TryGetProperty("short_id", out var sid) && !string.IsNullOrEmpty(sid.GetString())) qp.Add($"sid={sid.GetString()}");
                }
                else
                {
                    qp.Add("security=tls");
                }

                if (tlsObj.TryGetProperty("server_name", out var sni) && !string.IsNullOrEmpty(sni.GetString()))
                    qp.Add($"sni={Uri.EscapeDataString(sni.GetString()!)}");
                if (tlsObj.TryGetProperty("certificate_sha256", out var certSha) && !string.IsNullOrEmpty(certSha.GetString()))
                    qp.Add($"pcs={Uri.EscapeDataString(certSha.GetString()!)}");
                if (tlsObj.TryGetProperty("utls", out var utls) && utls.TryGetProperty("fingerprint", out var fp))
                    qp.Add($"fp={fp.GetString()}");
                if (tlsObj.TryGetProperty("insecure", out var ins) && ins.GetBoolean())
                    qp.Add("allowInsecure=1");

                if (tlsObj.TryGetProperty("alpn", out var alpnEl))
                {
                    string alpn = alpnEl.ValueKind == JsonValueKind.Array
                        ? string.Join(",", alpnEl.EnumerateArray().Select(x => x.GetString()))
                        : (alpnEl.GetString() ?? "");
                    if (!string.IsNullOrEmpty(alpn)) qp.Add($"alpn={alpn}");
                }
            }
            else
            {
                qp.Add("security=none");
            }

            if (item.TryGetProperty("transport", out var trObj))
            {
                string trType = trObj.TryGetProperty("type", out var ttEl) ? (ttEl.GetString() ?? "tcp") : "tcp";
                qp.Add($"type={trType}");

                if (trObj.TryGetProperty("path", out var pathEl) && !string.IsNullOrEmpty(pathEl.GetString()))
                {
                    string pStr = pathEl.GetString()!;
                    string cleanPath = Uri.EscapeDataString(Uri.UnescapeDataString(pStr)).Replace("%2F", "/").Replace("%2f", "/");
                    qp.Add($"path={cleanPath}");
                }
                if (trObj.TryGetProperty("host", out var hostEl))
                {
                    string hStr = hostEl.ValueKind == JsonValueKind.Array ? (hostEl.EnumerateArray().FirstOrDefault().GetString() ?? "") : (hostEl.GetString() ?? "");
                    if (!string.IsNullOrEmpty(hStr)) qp.Add($"host={Uri.EscapeDataString(hStr)}");
                }
                if (trObj.TryGetProperty("mode", out var modeEl) && !string.IsNullOrEmpty(modeEl.GetString()))
                    qp.Add($"mode={modeEl.GetString()}");
                if (trObj.TryGetProperty("service_name", out var svcEl) && !string.IsNullOrEmpty(svcEl.GetString()))
                    qp.Add($"serviceName={Uri.EscapeDataString(svcEl.GetString()!)}");

                if (trType == "xhttp")
                {
                    var extraDict = new Dictionary<string, object>();
                    if (trObj.TryGetProperty("x_padding_bytes", out var xpad) && !string.IsNullOrEmpty(xpad.GetString()))
                        extraDict["xPaddingBytes"] = xpad.GetString()!;
                    if (trObj.TryGetProperty("x_padding_placement", out var xpp) && !string.IsNullOrEmpty(xpp.GetString()))
                        extraDict["xPaddingPlacement"] = xpp.GetString()!;
                    if (trObj.TryGetProperty("x_padding_method", out var xpm) && !string.IsNullOrEmpty(xpm.GetString()))
                        extraDict["xPaddingMethod"] = xpm.GetString()!;
                    if (trObj.TryGetProperty("uplink_http_method", out var uhm) && !string.IsNullOrEmpty(uhm.GetString()))
                        extraDict["uplinkHttpMethod"] = uhm.GetString()!;
                    if (trObj.TryGetProperty("sc_max_each_post_bytes", out var smpb) && !string.IsNullOrEmpty(smpb.GetString()))
                        extraDict["scMaxEachPostBytes"] = smpb.GetString()!;
                    if (trObj.TryGetProperty("sc_min_posts_interval_ms", out var smpi) && !string.IsNullOrEmpty(smpi.GetString()))
                        extraDict["scMinPostsIntervalMs"] = smpi.GetString()!;
                    if (trObj.TryGetProperty("sc_max_buffered_posts", out var smbp) && smbp.ValueKind == JsonValueKind.Number)
                        extraDict["scMaxBufferedPosts"] = smbp.GetInt32();
                    if (trObj.TryGetProperty("no_grpc_header", out var ngh) && ngh.ValueKind == JsonValueKind.True)
                        extraDict["noGRPCHeader"] = true;
                    if (trObj.TryGetProperty("no_sse_header", out var nsh) && nsh.ValueKind == JsonValueKind.True)
                        extraDict["noSSEHeader"] = true;

                    if (trObj.TryGetProperty("xmux", out var xmuxEl) && xmuxEl.ValueKind == JsonValueKind.Object)
                    {
                        var xm = new Dictionary<string, object>();
                        if (xmuxEl.TryGetProperty("max_concurrency", out var mc) && !string.IsNullOrEmpty(mc.GetString())) xm["maxConcurrency"] = mc.GetString()!;
                        if (xmuxEl.TryGetProperty("max_connections", out var mconn) && !string.IsNullOrEmpty(mconn.GetString())) xm["maxConnections"] = mconn.GetString()!;
                        if (xmuxEl.TryGetProperty("c_max_reuse_times", out var cmrt) && !string.IsNullOrEmpty(cmrt.GetString())) xm["cMaxReuseTimes"] = cmrt.GetString()!;
                        if (xmuxEl.TryGetProperty("h_max_request_times", out var hrt) && !string.IsNullOrEmpty(hrt.GetString())) xm["hMaxRequestTimes"] = hrt.GetString()!;
                        if (xmuxEl.TryGetProperty("h_max_reusable_secs", out var hrs) && !string.IsNullOrEmpty(hrs.GetString())) xm["hMaxReusableSecs"] = hrs.GetString()!;
                        if (xmuxEl.TryGetProperty("h_keep_alive_period", out var hkap) && hkap.ValueKind == JsonValueKind.Number) xm["hKeepAlivePeriod"] = hkap.GetInt64();
                        if (xm.Count > 0) extraDict["xmux"] = xm;
                    }
                    if (extraDict.Count > 0)
                        qp.Add($"extra={Uri.EscapeDataString(JsonSerializer.Serialize(extraDict))}");
                }
            }
            else
            {
                qp.Add("type=tcp");
            }

            if (item.TryGetProperty("tls_fragment", out var fragObj) && fragObj.ValueKind == JsonValueKind.Object &&
                fragObj.TryGetProperty("enabled", out var fragEn) && fragEn.GetBoolean())
            {
                string fSize = fragObj.TryGetProperty("size", out var szEl) && !string.IsNullOrEmpty(szEl.GetString()) ? szEl.GetString()! : "100-200";
                string fSleep = fragObj.TryGetProperty("sleep", out var slEl) && !string.IsNullOrEmpty(slEl.GetString()) ? slEl.GetString()! : "2-8";
                qp.Add($"fragment={Uri.EscapeDataString($"{fSize},{fSleep}")}");
            }

            if (type == "vless")
            {
                if (item.TryGetProperty("packet_encoding", out var peEl) && !string.IsNullOrEmpty(peEl.GetString()))
                    qp.Add($"packetEncoding={peEl.GetString()}");
                qp.Add("mtu=1400");
            }

            return $"{type}://{cred}@{server}:{port}?{string.Join("&", qp)}#{Uri.EscapeDataString(tag)}";
        }
    }
}
