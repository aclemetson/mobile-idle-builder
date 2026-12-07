// Nightly audit: runs Unity Project Auditor in batchmode and writes a compact JSON for Claude to triage.
// The nightly workflow copies this file (and its asmdef) into Assets/NightlyAudit/Editor/ of a throwaway
// checkout and adds com.unity.project-auditor to that checkout's manifest; neither is committed to the game.
//
//   Unity.exe -batchmode -nographics -quit -projectPath . -buildTarget Android
//             -executeMethod NightlyAudit.ProjectAuditorCI.Run -auditOut <dir> -logFile <log>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Unity.ProjectAuditor.Editor;
using UnityEditor;
using UnityEngine;

namespace NightlyAudit
{
    public static class ProjectAuditorCI
    {
        const int MaxItemsPerCategory = 400;

        public static void Run()
        {
            string outDir = ArgValue("-auditOut") ?? "audit-out";
            Directory.CreateDirectory(outDir);
            try
            {
                var analysisParams = new AnalysisParams
                {
                    Platform = BuildTarget.Android,
                    // Release, as the store build is; Debug hides allocations the compiler would keep.
                    CodeOptimization = CodeOptimization.Release,
                };
                var report = new ProjectAuditor().Audit(analysisParams);
                report.Save(Path.Combine(outDir, "project-auditor.projectauditor"));
                File.WriteAllText(Path.Combine(outDir, "project-auditor.json"), ToJson(report), new UTF8Encoding(false));
                Debug.Log($"[NightlyAudit] Project Auditor finished: {report.NumTotalIssues} items");
                EditorApplication.Exit(0);
            }
            catch (Exception e)
            {
                Debug.LogError($"[NightlyAudit] Project Auditor failed: {e}");
                EditorApplication.Exit(1);
            }
        }

        // Only our own content: packages and third-party SDK folders are not ours to fix.
        static bool IsOurs(ReportItem item)
        {
            if (item.Category == IssueCategory.ProjectSetting) return true;
            string path = item.RelativePath ?? "";
            path = path.Replace('\\', '/');
            if (!path.StartsWith("Assets/")) return false;
            string[] skip = { "/Editor/", "/Tests/", "Assets/Plugins/", "Assets/TextMesh Pro/", "Assets/GoogleSignIn/",
                              "Assets/LevelPlay/", "Assets/Parse/", "Assets/MobileDependencyResolver/",
                              "Assets/Push Notifications/", "Assets/GeneratedLocalRepo/" };
            return !skip.Any(path.Contains);
        }

        static string ToJson(Report report)
        {
            var sb = new StringBuilder();
            sb.Append("{\"unityVersion\":").Append(Q(Application.unityVersion)).Append(",\"categories\":{");
            bool firstCat = true;
            foreach (IssueCategory cat in Enum.GetValues(typeof(IssueCategory)))
            {
                if (!report.HasCategory(cat)) continue;
                // Only real issues (insights such as asset lists are inventory, not findings), ours, worst first.
                // Compiler messages carry no descriptor, so they count as issues here (warnings = cleanliness night).
                List<ReportItem> items = report.FindByCategory(cat)
                    .Where(i => (i.IsIssue() || cat == IssueCategory.CodeCompilerMessage) && IsOurs(i))
                    .OrderBy(i => (int)i.Severity == 0 ? 99 : (int)i.Severity)
                    .ToList();
                if (items.Count == 0) continue;
                if (!firstCat) sb.Append(',');
                firstCat = false;
                sb.Append(Q(cat.ToString())).Append(":{\"total\":").Append(items.Count).Append(",\"items\":[");
                for (int n = 0; n < items.Count && n < MaxItemsPerCategory; n++)
                {
                    var i = items[n];
                    Descriptor d = null;
                    try { d = i.Id.IsValid() ? i.Id.GetDescriptor() : null; } catch { /* no descriptor */ }
                    if (n > 0) sb.Append(',');
                    sb.Append("{\"id\":").Append(Q(i.Id.IsValid() ? i.Id.ToString() : ""))
                      .Append(",\"severity\":").Append(Q(i.Severity.ToString()))
                      .Append(",\"title\":").Append(Q(d?.Title ?? ""))
                      .Append(",\"description\":").Append(Q(i.Description))
                      .Append(",\"path\":").Append(Q(i.RelativePath ?? ""))
                      .Append(",\"line\":").Append(i.Line)
                      .Append(",\"recommendation\":").Append(Q(d?.Recommendation ?? ""))
                      .Append('}');
                }
                sb.Append("]}");
            }
            sb.Append("}}");
            return sb.ToString();
        }

        static string Q(string s)
        {
            if (s == null) return "\"\"";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append($"\\u{(int)c:x4}"); else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        static string ArgValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, name);
            return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
        }
    }
}
