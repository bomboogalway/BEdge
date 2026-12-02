using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace BEdge.Core
{
    /// <summary>Generates TXT, JSON, and self-contained HTML reports for scans, removals, and verification.</summary>
    public static class ReportGenerator
    {
        public static string GenerateTxt(ScanResult scan, OperationRecord op = null, VerificationResult verification = null)
        {
            var sb = new StringBuilder();
            sb.AppendLine("================================================================================");
            sb.AppendLine("  BEdge – Microsoft Edge Removal Tool | Diagnostic Report");
            sb.AppendLine($"  Version: {BackupManager.AppVersion}   Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            sb.AppendLine("================================================================================");
            sb.AppendLine();

            if (scan?.System != null)
            {
                sb.AppendLine("[SYSTEM]");
                sb.AppendLine($"  OS           : {scan.System.Summary}");
                sb.AppendLine($"  Edition      : {scan.System.EditionId}");
                sb.AppendLine($"  Machine/User : {scan.System.MachineName} / {scan.System.UserName}");
                sb.AppendLine($"  Elevated     : {(scan.System.IsAdministrator ? "Yes (Administrator)" : "No (Standard User)")}");
                sb.AppendLine($"  Scan Time    : {scan.Time:yyyy-MM-dd HH:mm:ss} ({scan.Duration.TotalSeconds:0.0}s)");
                sb.AppendLine();
            }

            if (scan != null)
            {
                sb.AppendLine("[MICROSOFT EDGE INSTALLATIONS]");
                if (scan.Installations.Count == 0)
                    sb.AppendLine("  None detected.");
                else
                    foreach (var i in scan.Installations)
                        sb.AppendLine($"  • {i.DisplayName} | {i.ScopeText} | v{i.Version ?? "?"} | {i.StateText} | NoRemove={i.NoRemove} | {i.SizeText} | {i.ApplicationDir}");
                sb.AppendLine();

                sb.AppendLine("[WEBVIEW2 PROTECTION]");
                sb.AppendLine($"  Status     : {scan.WebView2.StatusText}");
                sb.AppendLine($"  Version    : {scan.WebView2.Version ?? "N/A"} ({scan.WebView2.Scope})");
                sb.AppendLine($"  Location   : {scan.WebView2.ApplicationDir ?? "N/A"}");
                sb.AppendLine($"  EdgeUpdate : {(scan.EdgeUpdate.Installed ? scan.EdgeUpdate.Version + " (Protected for WebView2: " + scan.EdgeUpdate.RequiredByWebView2 + ")" : "Not installed")}");
                foreach (var n in scan.WebView2.Notes) sb.AppendLine("  Note       : " + n);
                if (scan.WebView2.Dependents.Count > 0)
                {
                    sb.AppendLine($"  Dependent Applications ({scan.WebView2.Dependents.Count}):");
                    foreach (var d in scan.WebView2.Dependents)
                        sb.AppendLine($"    - {d.Name} ({d.Evidence}) [{d.Path}]");
                }
                sb.AppendLine();

                sb.AppendLine("[WINDOWS COMPONENT PROTECTION]");
                foreach (var c in scan.ProtectedComponents)
                    sb.AppendLine($"  • {c.Name,-34} : {c.State}");
                sb.AppendLine();

                if (scan.InternetExplorer != null)
                {
                    sb.AppendLine("[INTERNET EXPLORER 11]");
                    sb.AppendLine($"  Status     : {scan.InternetExplorer.StatusText}");
                    sb.AppendLine($"  Version    : {(string.IsNullOrEmpty(scan.InternetExplorer.Version) ? "N/A" : scan.InternetExplorer.Version)}");
                    sb.AppendLine($"  Feature    : {scan.InternetExplorer.FeatureState}");
                    sb.AppendLine($"  Capability : {scan.InternetExplorer.CapabilityState}");
                    foreach (var n in scan.InternetExplorer.Notes) sb.AppendLine("  Note       : " + n);
                    sb.AppendLine();
                }

                sb.AppendLine($"[DETECTED PROCESSES ({scan.Processes.Count}), TASKS ({scan.Tasks.Count}), SERVICES ({scan.Services.Count}), STARTUP ({scan.StartupEntries.Count}), POLICIES ({scan.Policies.Count})]");
                foreach (var p in scan.Processes) sb.AppendLine($"  Process : {p.Name} (PID {p.Pid}) [{p.Category}] {p.Path}");
                foreach (var t in scan.Tasks) sb.AppendLine($"  Task    : {t.Path} ({t.State}) [{t.Category}] {t.Command}");
                foreach (var s in scan.Services) sb.AppendLine($"  Service : {s.Name} ({s.Status}/{s.StartType}) [{s.Category}] {s.ImagePath}");
                foreach (var st in scan.StartupEntries) sb.AppendLine($"  Startup : {st.KeyPath}\\{st.ValueName} -> {st.Command}");
                foreach (var pol in scan.Policies) sb.AppendLine($"  Policy  : {pol.KeyPath}\\{pol.ValueName} = {pol.Value}");
                sb.AppendLine();

                sb.AppendLine($"[DETECTED LEFTOVERS ({scan.Leftovers.Count}, {Format.Bytes(scan.LeftoverBytes)})]");
                foreach (var l in scan.Leftovers)
                    sb.AppendLine($"  • [{l.RiskText}] [{l.CategoryText}] [{l.KindText}] {l.DisplayTarget} ({l.SizeText}) — {l.Evidence}");
                sb.AppendLine();
            }

            if (op != null)
            {
                sb.AppendLine($"[OPERATION: {op.Id} — {op.Kind}]");
                sb.AppendLine($"  Status   : {op.Summary}");
                sb.AppendLine($"  Started  : {op.StartTime:yyyy-MM-dd HH:mm:ss}   Ended: {op.EndTime:yyyy-MM-dd HH:mm:ss}");
                sb.AppendLine($"  Reclaimed: {Format.Bytes(op.BytesFreed)}");
                sb.AppendLine($"  Folder   : {op.Directory}");
                sb.AppendLine("  Actions:");
                foreach (var a in op.Actions)
                    sb.AppendLine($"    • [{a.Status}] [{a.TypeText}] {a.DisplayTarget} — {a.Message}");
                sb.AppendLine();
            }

            if (verification != null)
            {
                sb.AppendLine("[POST-OPERATION VERIFICATION]");
                foreach (var v in verification.Checks)
                    sb.AppendLine($"  • [{(v.Passed ? "PASS" : "WARN")}] {v.Name}: {v.Detail}");
                sb.AppendLine();
            }

            if (scan?.Warnings?.Count > 0)
            {
                sb.AppendLine("[WARNINGS]");
                foreach (var w in scan.Warnings) sb.AppendLine("  ! " + w);
            }

            return sb.ToString();
        }

        public static string GenerateJson(ScanResult scan, OperationRecord op = null, VerificationResult verification = null)
        {
            var payload = new
            {
                Product = "BEdge – Microsoft Edge Removal Tool",
                AppVersion = BackupManager.AppVersion,
                GeneratedAt = DateTime.Now,
                Scan = scan,
                Operation = op,
                Verification = verification
            };
            return JsonUtil.Serialize(payload);
        }

        public static string GenerateHtml(ScanResult scan, OperationRecord op = null, VerificationResult verification = null)
        {
            static string E(string s) => WebUtility.HtmlEncode(s ?? "");
            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">");
            sb.AppendLine("<title>BEdge – Microsoft Edge Removal Tool Report</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{font-family:'Inter','Segoe UI',system-ui,sans-serif;background:#141519;color:#ECEFF4;margin:0;padding:32px;line-height:1.5}");
            sb.AppendLine(".wrap{max-width:1160px;margin:0 auto}");
            sb.AppendLine("h1{margin:0 0 4px;font-size:26px;color:#fff}h2{margin:28px 0 12px;font-size:18px;color:#88C0D0;border-bottom:1px solid #2A2D37;padding-bottom:6px}");
            sb.AppendLine(".meta{color:#A3ACB9;font-size:13px;margin-bottom:20px}");
            sb.AppendLine(".grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(220px,1fr));gap:14px;margin-bottom:20px}");
            sb.AppendLine(".card{background:#1E2028;border:1px solid #2E323E;border-radius:10px;padding:14px}");
            sb.AppendLine(".card .lbl{font-size:12px;color:#9BA3B4;text-transform:uppercase;letter-spacing:.04em}.card .val{font-size:18px;font-weight:600;margin-top:4px}");
            sb.AppendLine("table{width:100%;border-collapse:collapse;background:#1E2028;border:1px solid #2E323E;border-radius:8px;overflow:hidden;font-size:13px}");
            sb.AppendLine("th,td{padding:9px 12px;text-align:left;border-bottom:1px solid #2A2D37;vertical-align:top}th{background:#252833;color:#CBD2DF;font-weight:600}");
            sb.AppendLine(".pill{display:inline-block;padding:2px 8px;border-radius:12px;font-size:11px;font-weight:600}");
            sb.AppendLine(".good{background:#173B26;color:#4AE18A}.warn{background:#3D2E10;color:#F0B449}.bad{background:#3E191C;color:#FF7B72}.info{background:#182E4A;color:#6EB5FF}");
            sb.AppendLine("code{font-family:Consolas,monospace;font-size:12px;color:#C8D3F5;word-break:break-all}");
            sb.AppendLine("</style></head><body><div class=\"wrap\">");

            sb.AppendLine("<h1>BEdge – Microsoft Edge Removal Tool</h1>");
            sb.AppendLine($"<div class=\"meta\">Version {E(BackupManager.AppVersion)} · Generated {DateTime.Now:yyyy-MM-dd HH:mm:ss} · {E(scan?.System?.Summary)}</div>");

            if (scan != null)
            {
                var wvPill = scan.WebView2.Status switch
                {
                    WebView2Status.Protected => "good",
                    WebView2Status.Installed => "info",
                    WebView2Status.RequiresAttention => "warn",
                    _ => "info"
                };
                sb.AppendLine("<div class=\"grid\">");
                sb.AppendLine($"<div class=\"card\"><div class=\"lbl\">Edge Installations</div><div class=\"val\">{scan.InstalledBrowsers.Count()} installed</div></div>");
                sb.AppendLine($"<div class=\"card\"><div class=\"lbl\">WebView2 Runtime</div><div class=\"val\"><span class=\"pill {wvPill}\">{E(scan.WebView2.StatusText)}</span> {E(scan.WebView2.Version)}</div></div>");
                sb.AppendLine($"<div class=\"card\"><div class=\"lbl\">Removable Storage</div><div class=\"val\">{E(Format.Bytes(scan.EstimatedRemovableBytes))}</div></div>");
                sb.AppendLine($"<div class=\"card\"><div class=\"lbl\">Leftover Items</div><div class=\"val\">{scan.Leftovers.Count}</div></div>");
                sb.AppendLine("</div>");

                sb.AppendLine("<h2>Microsoft Edge Installations</h2>");
                if (scan.Installations.Count == 0)
                    sb.AppendLine("<p>No Microsoft Edge browser installations detected.</p>");
                else
                {
                    sb.AppendLine("<table><tr><th>Channel</th><th>Scope</th><th>Version</th><th>State</th><th>Size</th><th>Location</th></tr>");
                    foreach (var i in scan.Installations)
                        sb.AppendLine($"<tr><td>{E(i.DisplayName)}</td><td>{E(i.ScopeText)}</td><td>{E(i.Version)}</td><td>{E(i.StateText)}{(i.NoRemove ? " (NoRemove)" : "")}</td><td>{E(i.SizeText)}</td><td><code>{E(i.ApplicationDir)}</code></td></tr>");
                    sb.AppendLine("</table>");
                }

                sb.AppendLine("<h2>WebView2 Protection &amp; Dependent Apps</h2>");
                sb.AppendLine($"<p>Status: <strong>{E(scan.WebView2.StatusText)}</strong> · Version: <code>{E(scan.WebView2.Version ?? "N/A")}</code> · Path: <code>{E(scan.WebView2.ApplicationDir ?? "N/A")}</code></p>");
                if (scan.WebView2.Dependents.Count > 0)
                {
                    sb.AppendLine("<table><tr><th>Application</th><th>Evidence</th><th>Location</th></tr>");
                    foreach (var d in scan.WebView2.Dependents)
                        sb.AppendLine($"<tr><td>{E(d.Name)}</td><td>{E(d.Evidence)}</td><td><code>{E(d.Path)}</code></td></tr>");
                    sb.AppendLine("</table>");
                }

                sb.AppendLine("<h2>Protected Windows Components</h2>");
                sb.AppendLine("<table><tr><th>Component</th><th>Description</th><th>State</th></tr>");
                foreach (var c in scan.ProtectedComponents)
                    sb.AppendLine($"<tr><td>{E(c.Name)}</td><td>{E(c.Description)}</td><td><span class=\"pill {(c.Healthy ? "good" : "warn")}\">{E(c.State)}</span></td></tr>");
                sb.AppendLine("</table>");

                if (scan.InternetExplorer != null)
                {
                    sb.AppendLine("<h2>Internet Explorer 11</h2>");
                    sb.AppendLine($"<p>Status: <strong>{E(scan.InternetExplorer.StatusText)}</strong> · Version: <code>{E(string.IsNullOrEmpty(scan.InternetExplorer.Version) ? "N/A" : scan.InternetExplorer.Version)}</code> · Feature: <code>{E(scan.InternetExplorer.FeatureState)}</code> · Capability: <code>{E(scan.InternetExplorer.CapabilityState)}</code></p>");
                }

                sb.AppendLine($"<h2>Detected Leftovers ({scan.Leftovers.Count})</h2>");
                if (scan.Leftovers.Count == 0) sb.AppendLine("<p>No browser-specific leftovers detected.</p>");
                else
                {
                    sb.AppendLine("<table><tr><th>Risk</th><th>Category</th><th>Kind</th><th>Target</th><th>Size</th><th>Evidence</th></tr>");
                    foreach (var l in scan.Leftovers)
                        sb.AppendLine($"<tr><td><span class=\"pill {(l.Risk == RiskLevel.Safe ? "good" : "warn")}\">{E(l.RiskText)}</span></td><td>{E(l.CategoryText)}</td><td>{E(l.KindText)}</td><td><code>{E(l.DisplayTarget)}</code></td><td>{E(l.SizeText)}</td><td>{E(l.Evidence)}</td></tr>");
                    sb.AppendLine("</table>");
                }
            }

            if (op != null)
            {
                sb.AppendLine($"<h2>Operation Record — {E(op.Kind)} ({E(op.Id)})</h2>");
                sb.AppendLine($"<p>{E(op.Summary)} · Space reclaimed: <strong>{E(Format.Bytes(op.BytesFreed))}</strong> · Folder: <code>{E(op.Directory)}</code></p>");
                sb.AppendLine("<table><tr><th>Type</th><th>Target</th><th>Status</th><th>Details</th></tr>");
                foreach (var a in op.Actions)
                {
                    var cls = a.Status switch { ActionStatus.Succeeded => "good", ActionStatus.Failed => "bad", ActionStatus.Blocked => "warn", _ => "info" };
                    sb.AppendLine($"<tr><td>{E(a.TypeText)}</td><td><code>{E(a.DisplayTarget)}</code></td><td><span class=\"pill {cls}\">{a.Status}</span></td><td>{E(a.Message)}</td></tr>");
                }
                sb.AppendLine("</table>");
            }

            if (verification != null)
            {
                sb.AppendLine("<h2>Verification Results</h2>");
                sb.AppendLine("<table><tr><th>Check</th><th>Status</th><th>Detail</th></tr>");
                foreach (var v in verification.Checks)
                    sb.AppendLine($"<tr><td>{E(v.Name)}</td><td><span class=\"pill {(v.Passed ? "good" : "warn")}\">{(v.Passed ? "PASS" : "ATTENTION")}</span></td><td>{E(v.Detail)}</td></tr>");
                sb.AppendLine("</table>");
            }

            sb.AppendLine("</div></body></html>");
            return sb.ToString();
        }

        public static string Export(string path, string format, ScanResult scan, OperationRecord op = null, VerificationResult verification = null)
        {
            var fmt = (format ?? Path.GetExtension(path)?.TrimStart('.')).ToLowerInvariant();
            string content = fmt switch
            {
                "json" => GenerateJson(scan, op, verification),
                "html" or "htm" => GenerateHtml(scan, op, verification),
                _ => GenerateTxt(scan, op, verification)
            };
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            File.WriteAllText(path, content, new UTF8Encoding(false));
            LoggingService.Info($"Exported {fmt.ToUpperInvariant()} report to {path}");
            return path;
        }

        public static string AutoSave(string format, ScanResult scan, OperationRecord op = null, VerificationResult verification = null)
        {
            var ext = (format ?? "html").TrimStart('.').ToLowerInvariant();
            var name = $"BEdge_Report_{DateTime.Now:yyyyMMdd_HHmmss}.{ext}";
            return Export(Path.Combine(KnownPaths.ReportsDir, name), ext, scan, op, verification);
        }
    }
}
