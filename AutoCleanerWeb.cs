using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("AutoCleaner Server - Gestor Visual de Borrado Programado")]
[assembly: AssemblyDescription("Programa nativo .NET para programar tareas de borrado automatico en Windows Server")]
[assembly: AssemblyCompany("Administracion de Servidores")]
[assembly: AssemblyProduct("AutoCleaner Server")]
[assembly: AssemblyCopyright("Copyright (c) 2026")]
[assembly: AssemblyVersion("2.1.0.0")]
[assembly: AssemblyFileVersion("2.1.0.0")]

namespace AutoCleanerWeb
{
    public class DeleteTask
    {
        public string id { get; set; }
        public string name { get; set; }
        public string description { get; set; }
        public string folder_path { get; set; }
        public bool enabled { get; set; }

        public string schedule_type { get; set; }
        public int day_of_month { get; set; }
        public int day_of_week { get; set; }
        public string run_time { get; set; }
        public string once_date { get; set; }
        public bool sync_win_task { get; set; }

        public string date_field { get; set; }
        public string date_rule_type { get; set; }
        public string date_from { get; set; }
        public string date_to { get; set; }
        public int prev_month_day_from { get; set; }
        public int prev_month_day_to { get; set; }
        public int older_than_days { get; set; }

        public bool include_subfolders { get; set; }
        public bool remove_empty_folders { get; set; }
        public string target_extensions { get; set; }
        public string target_name_patterns { get; set; }

        public string keep_name_patterns { get; set; }
        public string keep_extensions { get; set; }
        public string keep_date_from { get; set; }
        public string keep_date_to { get; set; }
        public string keep_days_of_month { get; set; }
        public bool keep_first_of_month { get; set; }
        public bool keep_last_of_month { get; set; }
        public int keep_newest_count { get; set; }
        public int keep_recent_days { get; set; }

        public string created_at { get; set; }
        public string last_run_at { get; set; }
        public string last_run_status { get; set; }
    }

    public class FileDecision
    {
        public string path { get; set; }
        public string rel_path { get; set; }
        public string name { get; set; }
        public long size { get; set; }
        public string file_date { get; set; }
        public string file_datetime { get; set; }
        public string action { get; set; }
        public string reason { get; set; }
    }

    public class ExecutionReport
    {
        public string id { get; set; }
        public string task_id { get; set; }
        public string task_name { get; set; }
        public string folder_path { get; set; }
        public bool dry_run { get; set; }
        public string executed_at { get; set; }
        public string effective_window { get; set; }
        public int total_files_scanned { get; set; }
        public int files_to_delete { get; set; }
        public int files_kept { get; set; }
        public int errors_count { get; set; }
        public long bytes_freed { get; set; }
        public string status { get; set; }
        public string message { get; set; }
        public List<FileDecision> decisions { get; set; }

        public ExecutionReport()
        {
            decisions = new List<FileDecision>();
        }
    }

    public class IdRequest
    {
        public string id { get; set; }
        public bool dry_run { get; set; }
    }

    public static class AppStore
    {
        public static readonly object SyncLock = new object();
        public static string BaseDir { get; private set; }
        public static string DataDir { get; private set; }
        public static string LogsDir { get; private set; }
        public static string TasksFile { get; private set; }
        public static string HistoryFile { get; private set; }
        public static List<DeleteTask> Tasks { get; set; }
        public static List<ExecutionReport> History { get; set; }

        private static JavaScriptSerializer NewSerializer()
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 50 * 1024 * 1024;
            return js;
        }

        public static void Init()
        {
            BaseDir = AppDomain.CurrentDomain.BaseDirectory;
            DataDir = Path.Combine(BaseDir, "data");
            LogsDir = Path.Combine(BaseDir, "logs");
            try
            {
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(LogsDir);
            }
            catch
            {
                BaseDir = Directory.GetCurrentDirectory();
                DataDir = Path.Combine(BaseDir, "data");
                LogsDir = Path.Combine(BaseDir, "logs");
                Directory.CreateDirectory(DataDir);
                Directory.CreateDirectory(LogsDir);
            }

            TasksFile = Path.Combine(DataDir, "tasks.json");
            HistoryFile = Path.Combine(DataDir, "history.json");
            Tasks = new List<DeleteTask>();
            History = new List<ExecutionReport>();
            Load();
        }

        public static void Load()
        {
            lock (SyncLock)
            {
                JavaScriptSerializer js = NewSerializer();
                try
                {
                    if (File.Exists(TasksFile))
                    {
                        string raw = File.ReadAllText(TasksFile, Encoding.UTF8);
                        List<DeleteTask> loaded = js.Deserialize<List<DeleteTask>>(raw);
                        if (loaded != null) Tasks = loaded;
                    }
                }
                catch { }

                try
                {
                    if (File.Exists(HistoryFile))
                    {
                        string raw = File.ReadAllText(HistoryFile, Encoding.UTF8);
                        List<ExecutionReport> loaded = js.Deserialize<List<ExecutionReport>>(raw);
                        if (loaded != null) History = loaded;
                    }
                }
                catch { }
            }
        }

        public static void SaveTasksLocked()
        {
            try
            {
                JavaScriptSerializer js = NewSerializer();
                File.WriteAllText(TasksFile, js.Serialize(Tasks), Encoding.UTF8);
            }
            catch { }
        }

        public static void AddHistory(ExecutionReport rep)
        {
            lock (SyncLock)
            {
                try
                {
                    string modeTag = rep.dry_run ? "SIMULACION" : "EXEC";
                    string logName = String.Format("{0:yyyy-MM-dd_HHmmss}_{1}_{2}.log", DateTime.Now, modeTag, CleanerEngine.SanitizeName(rep.task_name));
                    string logPath = Path.Combine(LogsDir, logName);
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine("====================================================================");
                    sb.AppendLine("AutoCleaner Server - Reporte de " + modeTag);
                    sb.AppendLine("Tarea:          " + rep.task_name + " (" + rep.task_id + ")");
                    sb.AppendLine("Carpeta:        " + rep.folder_path);
                    sb.AppendLine("Fecha Ejec.:    " + rep.executed_at);
                    sb.AppendLine("Ventana Fechas: " + rep.effective_window);
                    sb.AppendLine(String.Format("Escaneados:     {0} | A Borrar/Borrados: {1} | Conservados: {2} | Errores: {3}",
                        rep.total_files_scanned, rep.files_to_delete, rep.files_kept, rep.errors_count));
                    sb.AppendLine("Espacio:        " + CleanerEngine.FormatBytes(rep.bytes_freed));
                    sb.AppendLine("====================================================================");
                    sb.AppendLine();
                    foreach (FileDecision d in rep.decisions)
                    {
                        sb.AppendLine(String.Format("[{0,-7}] {1,-19} | {2,10} | {3,-35} | {4}",
                            d.action, d.file_datetime, CleanerEngine.FormatBytes(d.size), d.rel_path, d.reason));
                    }
                    File.WriteAllText(logPath, sb.ToString(), Encoding.UTF8);
                }
                catch { }

                ExecutionReport stored = new ExecutionReport
                {
                    id = rep.id,
                    task_id = rep.task_id,
                    task_name = rep.task_name,
                    folder_path = rep.folder_path,
                    dry_run = rep.dry_run,
                    executed_at = rep.executed_at,
                    effective_window = rep.effective_window,
                    total_files_scanned = rep.total_files_scanned,
                    files_to_delete = rep.files_to_delete,
                    files_kept = rep.files_kept,
                    errors_count = rep.errors_count,
                    bytes_freed = rep.bytes_freed,
                    status = rep.status,
                    message = rep.message,
                    decisions = rep.decisions.Take(250).ToList()
                };
                History.Insert(0, stored);
                if (History.Count > 100) History = History.Take(100).ToList();

                try
                {
                    JavaScriptSerializer js = NewSerializer();
                    File.WriteAllText(HistoryFile, js.Serialize(History), Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    public static class CleanerEngine
    {
        public static bool IsDangerousRoot(string p)
        {
            if (String.IsNullOrWhiteSpace(p)) return true;
            string clean = Path.GetFullPath(p).TrimEnd('\\', '/');
            if (clean.Length <= 3 && clean.Contains(":")) return true;
            string low = clean.ToLowerInvariant();
            if (low == @"c:\windows" || low == @"c:\windows\system32" || low == @"c:\program files" || low == @"c:\program files (x86)")
                return true;
            return false;
        }

        public static ExecutionReport EvaluateOrExecuteTask(DeleteTask task, bool dryRun, DateTime now)
        {
            ExecutionReport rep = new ExecutionReport
            {
                id = "run_" + now.Ticks.ToString(),
                task_id = task.id ?? "",
                task_name = task.name ?? "Tarea",
                folder_path = task.folder_path ?? "",
                dry_run = dryRun,
                executed_at = now.ToString("yyyy-MM-dd HH:mm:ss")
            };

            if (String.IsNullOrWhiteSpace(task.folder_path) || !Directory.Exists(task.folder_path))
            {
                rep.status = "ERROR";
                rep.message = "La carpeta no existe o no es accesible: " + task.folder_path;
                return rep;
            }
            if (IsDangerousRoot(task.folder_path))
            {
                rep.status = "ERROR";
                rep.message = "Por seguridad, no se permite ejecutar borrado directamente sobre la raiz del disco (" + task.folder_path + ").";
                return rep;
            }

            DateTime winStart, winEnd;
            string winDesc;
            ComputeDateWindow(task, now, out winStart, out winEnd, out winDesc);
            rep.effective_window = winDesc;

            List<string> targetExts = ParseExtensions(task.target_extensions);
            List<string> targetPats = ParsePatterns(task.target_name_patterns);
            List<string> keepPats = ParsePatterns(task.keep_name_patterns);
            List<string> keepExts = ParseExtensions(task.keep_extensions);
            HashSet<int> keepDays = ParseDays(task.keep_days_of_month);

            DateTime keepFrom = DateTime.MinValue;
            DateTime keepTo = DateTime.MaxValue;
            bool hasKeepDateRange = false;
            if (!String.IsNullOrWhiteSpace(task.keep_date_from) && !String.IsNullOrWhiteSpace(task.keep_date_to))
            {
                DateTime k1, k2;
                if (DateTime.TryParseExact(task.keep_date_from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out k1) &&
                    DateTime.TryParseExact(task.keep_date_to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out k2))
                {
                    keepFrom = k1.Date;
                    keepTo = k2.Date.AddDays(1).AddTicks(-1);
                    hasKeepDateRange = true;
                }
            }

            List<FileInfo> files = new List<FileInfo>();
            try
            {
                SearchOption opt = task.include_subfolders ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
                DirectoryInfo di = new DirectoryInfo(task.folder_path);
                files.AddRange(di.GetFiles("*", opt));
            }
            catch (Exception ex)
            {
                rep.status = "ERROR";
                rep.message = "Error al explorar la carpeta: " + ex.Message;
                return rep;
            }

            files.Sort(delegate(FileInfo a, FileInfo b)
            {
                DateTime ta = (task.date_field == "created") ? a.CreationTime : a.LastWriteTime;
                DateTime tb = (task.date_field == "created") ? b.CreationTime : b.LastWriteTime;
                return tb.CompareTo(ta);
            });

            rep.total_files_scanned = files.Count;

            HashSet<string> newestProtected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (task.keep_newest_count > 0)
            {
                for (int i = 0; i < files.Count && i < task.keep_newest_count; i++)
                {
                    newestProtected.Add(files[i].FullName);
                }
            }

            string rootClean = Path.GetFullPath(task.folder_path).TrimEnd('\\') + "\\";

            foreach (FileInfo fi in files)
            {
                DateTime fTime = (task.date_field == "created") ? fi.CreationTime : fi.LastWriteTime;
                string rel = fi.FullName.StartsWith(rootClean, StringComparison.OrdinalIgnoreCase)
                    ? fi.FullName.Substring(rootClean.Length)
                    : fi.Name;

                FileDecision dec = new FileDecision
                {
                    path = fi.FullName,
                    rel_path = rel,
                    name = fi.Name,
                    size = fi.Length,
                    file_date = fTime.ToString("yyyy-MM-dd"),
                    file_datetime = fTime.ToString("yyyy-MM-dd HH:mm")
                };

                // 1. Inclusion filters
                if (targetExts.Count > 0)
                {
                    string ext = (fi.Extension ?? "").ToLowerInvariant();
                    if (!targetExts.Contains(ext))
                    {
                        dec.action = "KEEP";
                        dec.reason = "No coincide con las extensiones a borrar (" + task.target_extensions + ")";
                        rep.files_kept++;
                        rep.decisions.Add(dec);
                        continue;
                    }
                }
                if (targetPats.Count > 0)
                {
                    string matched;
                    if (!MatchesAnyPattern(fi.Name, targetPats, out matched))
                    {
                        dec.action = "KEEP";
                        dec.reason = "El nombre no coincide con el filtro a borrar (" + task.target_name_patterns + ")";
                        rep.files_kept++;
                        rep.decisions.Add(dec);
                        continue;
                    }
                }

                // 2. Date window
                if (fTime < winStart || fTime > winEnd)
                {
                    dec.action = "KEEP";
                    dec.reason = "Fuera del rango de fechas a borrar (" + winDesc + ")";
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }

                // 3. Retention rules
                if (keepExts.Count > 0)
                {
                    string ext = (fi.Extension ?? "").ToLowerInvariant();
                    if (keepExts.Contains(ext))
                    {
                        dec.action = "KEEP";
                        dec.reason = "Protegido por extension excluida (" + ext + ")";
                        rep.files_kept++;
                        rep.decisions.Add(dec);
                        continue;
                    }
                }
                if (keepPats.Count > 0)
                {
                    string matched;
                    if (MatchesAnyPattern(fi.Name, keepPats, out matched))
                    {
                        dec.action = "KEEP";
                        dec.reason = "Protegido por regla 'Solo deja nombre/patron' (" + matched + ")";
                        rep.files_kept++;
                        rep.decisions.Add(dec);
                        continue;
                    }
                }
                if (hasKeepDateRange && fTime >= keepFrom && fTime <= keepTo)
                {
                    dec.action = "KEEP";
                    dec.reason = String.Format("Protegido por rango de fechas a conservar ({0} a {1})", task.keep_date_from, task.keep_date_to);
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }
                if (task.keep_first_of_month && fTime.Day == 1)
                {
                    dec.action = "KEEP";
                    dec.reason = "Protegido por regla: Conservar archivos del dia 1 de cada mes";
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }
                if (task.keep_last_of_month && fTime.Day == DateTime.DaysInMonth(fTime.Year, fTime.Month))
                {
                    dec.action = "KEEP";
                    dec.reason = "Protegido por regla: Conservar archivos del ultimo dia del mes";
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }
                if (keepDays.Contains(fTime.Day))
                {
                    dec.action = "KEEP";
                    dec.reason = String.Format("Protegido por regla: Conservar archivos del dia {0} del mes", fTime.Day);
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }
                if (task.keep_recent_days > 0 && fTime > now.AddDays(-task.keep_recent_days))
                {
                    dec.action = "KEEP";
                    dec.reason = String.Format("Protegido por tener menos de {0} dias de antiguedad", task.keep_recent_days);
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }
                if (newestProtected.Contains(fi.FullName))
                {
                    dec.action = "KEEP";
                    dec.reason = String.Format("Protegido por estar entre los {0} archivos mas recientes", task.keep_newest_count);
                    rep.files_kept++;
                    rep.decisions.Add(dec);
                    continue;
                }

                // Qualifies for deletion
                if (dryRun)
                {
                    dec.action = "DELETE";
                    dec.reason = "Cumple condicion de borrado (" + winDesc + ")";
                    rep.files_to_delete++;
                    rep.bytes_freed += fi.Length;
                }
                else
                {
                    try
                    {
                        File.SetAttributes(fi.FullName, FileAttributes.Normal);
                        File.Delete(fi.FullName);
                        dec.action = "DELETED";
                        dec.reason = "Borrado exitosamente (" + winDesc + ")";
                        rep.files_to_delete++;
                        rep.bytes_freed += fi.Length;
                    }
                    catch (Exception ex)
                    {
                        dec.action = "ERROR";
                        dec.reason = "No se pudo borrar: " + ex.Message;
                        rep.errors_count++;
                    }
                }
                rep.decisions.Add(dec);
            }

            if (!dryRun && task.include_subfolders && task.remove_empty_folders)
            {
                RemoveEmptySubdirs(task.folder_path);
            }

            if (dryRun)
            {
                rep.status = "DRY_RUN";
                rep.message = String.Format("Simulacion completada: {0} archivos se borraran ({1}) y {2} archivos se conservaran.",
                    rep.files_to_delete, FormatBytes(rep.bytes_freed), rep.files_kept);
            }
            else if (rep.errors_count > 0)
            {
                rep.status = "PARTIAL";
                rep.message = String.Format("Ejecucion con advertencias: {0} borrados ({1}), {2} conservados, {3} errores.",
                    rep.files_to_delete, FormatBytes(rep.bytes_freed), rep.files_kept, rep.errors_count);
            }
            else
            {
                rep.status = "SUCCESS";
                rep.message = String.Format("Ejecucion exitosa: {0} archivos borrados ({1} liberados) y {2} conservados.",
                    rep.files_to_delete, FormatBytes(rep.bytes_freed), rep.files_kept);
            }

            return rep;
        }

        private static void ComputeDateWindow(DeleteTask task, DateTime now, out DateTime start, out DateTime end, out string desc)
        {
            if (task.date_rule_type == "date_range")
            {
                DateTime t1, t2;
                if (!String.IsNullOrWhiteSpace(task.date_from) && !String.IsNullOrWhiteSpace(task.date_to) &&
                    DateTime.TryParseExact(task.date_from.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t1) &&
                    DateTime.TryParseExact(task.date_to.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t2))
                {
                    start = t1.Date;
                    end = t2.Date.AddDays(1).AddTicks(-1);
                    desc = String.Format("Desde {0:yyyy-MM-dd} hasta {1:yyyy-MM-dd}", start, end);
                    return;
                }
            }
            else if (task.date_rule_type == "prev_month")
            {
                DateTime firstCurr = new DateTime(now.Year, now.Month, 1);
                DateTime lastPrev = firstCurr.AddDays(-1);
                int maxDay = lastPrev.Day;
                int dFrom = Math.Max(1, Math.Min(maxDay, task.prev_month_day_from <= 0 ? 1 : task.prev_month_day_from));
                int dTo = task.prev_month_day_to <= 0 ? maxDay : Math.Max(dFrom, Math.Min(maxDay, task.prev_month_day_to));
                start = new DateTime(lastPrev.Year, lastPrev.Month, dFrom, 0, 0, 0);
                end = new DateTime(lastPrev.Year, lastPrev.Month, dTo, 23, 59, 59);
                desc = String.Format("Mes anterior ({0:yyyy-MM-dd} al {1:yyyy-MM-dd})", start, end);
                return;
            }
            else if (task.date_rule_type == "current_month_days")
            {
                int maxDay = DateTime.DaysInMonth(now.Year, now.Month);
                int dFrom = Math.Max(1, Math.Min(maxDay, task.prev_month_day_from <= 0 ? 1 : task.prev_month_day_from));
                int dTo = task.prev_month_day_to <= 0 ? maxDay : Math.Max(dFrom, Math.Min(maxDay, task.prev_month_day_to));
                start = new DateTime(now.Year, now.Month, dFrom, 0, 0, 0);
                end = new DateTime(now.Year, now.Month, dTo, 23, 59, 59);
                desc = String.Format("Mes actual ({0:yyyy-MM-dd} al {1:yyyy-MM-dd})", start, end);
                return;
            }
            else if (task.date_rule_type == "older_than_days")
            {
                int days = Math.Max(0, task.older_than_days);
                start = new DateTime(1970, 1, 1);
                end = now.AddDays(-days);
                desc = String.Format("Anteriores a {0:yyyy-MM-dd HH:mm} (> {1} dias)", end, days);
                return;
            }

            start = new DateTime(1970, 1, 1);
            end = new DateTime(2100, 12, 31, 23, 59, 59);
            desc = "Todas las fechas";
        }

        public static List<string> ParseExtensions(string raw)
        {
            List<string> list = new List<string>();
            if (String.IsNullOrWhiteSpace(raw)) return list;
            char[] seps = new char[] { ',', ';', ' ', '\t', '|', '\r', '\n' };
            foreach (string p in raw.Split(seps, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = p.Trim().ToLowerInvariant().Replace("*", "").Replace("?", "").Trim().TrimStart('.');
                if (s.Length == 0) continue;
                s = "." + s;
                if (!list.Contains(s)) list.Add(s);
            }
            return list;
        }

        public static List<string> ParsePatterns(string raw)
        {
            List<string> list = new List<string>();
            if (String.IsNullOrWhiteSpace(raw)) return list;
            char[] seps = new char[] { ',', ';', '\r', '\n' };
            foreach (string p in raw.Split(seps, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = p.Trim().ToLowerInvariant();
                if (s.Length > 0 && !list.Contains(s)) list.Add(s);
            }
            return list;
        }

        public static HashSet<int> ParseDays(string raw)
        {
            HashSet<int> res = new HashSet<int>();
            if (String.IsNullOrWhiteSpace(raw)) return res;
            foreach (string p in raw.Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int d;
                if (int.TryParse(p.Trim(), out d) && d >= 1 && d <= 31) res.Add(d);
            }
            return res;
        }

        private static bool MatchesAnyPattern(string name, List<string> patterns, out string matched)
        {
            string low = name.ToLowerInvariant();
            foreach (string pat in patterns)
            {
                if (pat.Contains("*") || pat.Contains("?"))
                {
                    string regex = "^" + Regex.Escape(pat).Replace("\\*", ".*").Replace("\\?", ".") + "$";
                    if (Regex.IsMatch(low, regex, RegexOptions.IgnoreCase))
                    {
                        matched = pat;
                        return true;
                    }
                }
                else if (low.Contains(pat))
                {
                    matched = pat;
                    return true;
                }
            }
            matched = "";
            return false;
        }

        private static void RemoveEmptySubdirs(string root)
        {
            try
            {
                foreach (string d in Directory.GetDirectories(root))
                {
                    RemoveEmptySubdirs(d);
                    if (Directory.GetFiles(d).Length == 0 && Directory.GetDirectories(d).Length == 0)
                        Directory.Delete(d, false);
                }
            }
            catch { }
        }

        public static string SyncTaskWithWindowsScheduler(DeleteTask task)
        {
            string exePath = Application.ExecutablePath;
            string taskWinName = String.Format("\\AutoCleanerServer\\{0}_{1}", SanitizeName(task.name), task.id);

            if (!task.enabled || !task.sync_win_task || task.schedule_type == "manual")
            {
                RunSchtasks(String.Format("/Delete /TN \"{0}\" /F", taskWinName));
                return "Desvinculado del Programador de Tareas de Windows";
            }

            string runTime = String.IsNullOrWhiteSpace(task.run_time) ? "02:00" : task.run_time.Trim();
            string tr = String.Format("\\\"{0}\\\" --run-task {1}", exePath, task.id);
            string sc = "/SC DAILY";
            if (task.schedule_type == "monthly")
            {
                sc = (task.day_of_month <= 0 || task.day_of_month > 31)
                    ? "/SC MONTHLY /M * /MO LASTDAY"
                    : String.Format("/SC MONTHLY /D {0}", task.day_of_month);
            }
            else if (task.schedule_type == "weekly")
            {
                string[] days = new string[] { "SUN", "MON", "TUE", "WED", "THU", "FRI", "SAT" };
                int dow = Math.Max(0, Math.Min(6, task.day_of_week));
                sc = "/SC WEEKLY /D " + days[dow];
            }

            if (RunSchtasks(String.Format("/Create /F /TN \"{0}\" /TR \"{1}\" {2} /ST {3} /RU SYSTEM /RL HIGHEST", taskWinName, tr, sc, runTime)))
                return "Registrado en Windows Server como SYSTEM (corre 24/7 aun con sesion cerrada)";

            if (RunSchtasks(String.Format("/Create /F /TN \"{0}\" /TR \"{1}\" {2} /ST {3}", taskWinName, tr, sc, runTime)))
                return "Registrado en Programador de Tareas de Windows (usuario actual)";

            return "Guardado localmente (ejecuta como Administrador para sincronizar con SYSTEM)";
        }

        public static void EnsureStartupDaemon()
        {
            string exePath = Application.ExecutablePath;
            string tr = String.Format("\\\"{0}\\\" --daemon", exePath);
            if (!RunSchtasks(String.Format("/Create /F /TN \"\\AutoCleanerServer\\ServicioResidente\" /TR \"{0}\" /SC ONSTART /RU SYSTEM /RL HIGHEST", tr)))
            {
                RunSchtasks(String.Format("/Create /F /TN \"\\AutoCleanerServer\\ServicioResidente\" /TR \"{0}\" /SC ONLOGON", tr));
            }
        }

        public static void RemoveTaskFromWindowsScheduler(DeleteTask task)
        {
            string taskWinName = String.Format("\\AutoCleanerServer\\{0}_{1}", SanitizeName(task.name), task.id);
            RunSchtasks(String.Format("/Delete /TN \"{0}\" /F", taskWinName));
        }

        private static bool RunSchtasks(string args)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo("schtasks.exe", args);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                using (Process p = Process.Start(psi))
                {
                    p.WaitForExit(4000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        public static bool IsTaskDue(DeleteTask t, DateTime now)
        {
            if (!t.enabled || t.schedule_type == "manual") return false;
            string hm = String.IsNullOrWhiteSpace(t.run_time) ? "02:00" : t.run_time.Trim();
            if (now.ToString("HH:mm") != hm) return false;
            if (!String.IsNullOrEmpty(t.last_run_at) && t.last_run_at.StartsWith(now.ToString("yyyy-MM-dd HH:mm"))) return false;

            if (t.schedule_type == "monthly")
            {
                if (t.day_of_month == 0) return now.Day == DateTime.DaysInMonth(now.Year, now.Month);
                return now.Day == t.day_of_month;
            }
            if (t.schedule_type == "weekly") return (int)now.DayOfWeek == t.day_of_week;
            if (t.schedule_type == "daily") return true;
            if (t.schedule_type == "once") return now.ToString("yyyy-MM-dd") == (t.once_date ?? "");
            return false;
        }

        public static string CreateDemoFolder(string baseDir, DateTime now, out int createdCount)
        {
            string demoDir = Path.Combine(baseDir, "Carpeta_Prueba_Demo");
            Directory.CreateDirectory(demoDir);
            DateTime firstCurr = new DateTime(now.Year, now.Month, 1);
            DateTime lastPrev = firstCurr.AddDays(-1);
            int py = lastPrev.Year, pm = lastPrev.Month;

            var specs = new[]
            {
                new { Name = String.Format("backup_{0:0000}_{1:00}_01_apertura.rar", py, pm), Date = new DateTime(py, pm, 1, 8, 30, 0), Size = 20480 },
                new { Name = String.Format("backup_{0:0000}_{1:00}_05.zip", py, pm), Date = new DateTime(py, pm, 5, 14, 15, 0), Size = 15360 },
                new { Name = String.Format("log_transacciones_{0:0000}_{1:00}_12.log", py, pm), Date = new DateTime(py, pm, 12, 11, 0, 0), Size = 45056 },
                new { Name = String.Format("reporte_quincenal_{0:0000}_{1:00}_15_IMPORTANTE.xlsx", py, pm), Date = new DateTime(py, pm, 15, 17, 45, 0), Size = 32768 },
                new { Name = String.Format("temporal_sistema_{0:0000}_{1:00}_20.zip", py, pm), Date = new DateTime(py, pm, 20, 9, 20, 0), Size = 61440 },
                new { Name = String.Format("backup_diario_{0:0000}_{1:00}_25.rar", py, pm), Date = new DateTime(py, pm, 25, 22, 0, 0), Size = 51200 },
                new { Name = String.Format("cierre_mensual_{0:0000}_{1:00}_{2:00}.rar", py, pm, lastPrev.Day), Date = new DateTime(py, pm, lastPrev.Day, 23, 30, 0), Size = 81920 },
                new { Name = String.Format("operaciones_mes_actual_{0:yyyy_MM_dd}.log", now), Date = now.AddHours(-2), Size = 12288 }
            };

            createdCount = 0;
            foreach (var s in specs)
            {
                string p = Path.Combine(demoDir, s.Name);
                File.WriteAllBytes(p, new byte[s.Size]);
                File.SetCreationTime(p, s.Date);
                File.SetLastWriteTime(p, s.Date);
                createdCount++;
            }
            return demoDir;
        }

        public static string SanitizeName(string s)
        {
            if (String.IsNullOrWhiteSpace(s)) return "tarea";
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else if (c == ' ') sb.Append('_');
            }
            return sb.Length > 0 ? sb.ToString() : "tarea";
        }

        public static string FormatBytes(long b)
        {
            if (b < 1024) return b + " B";
            double kb = b / 1024.0;
            if (kb < 1024) return kb.ToString("0.00") + " KB";
            double mb = kb / 1024.0;
            if (mb < 1024) return mb.ToString("0.00") + " MB";
            return (mb / 1024.0).ToString("0.00") + " GB";
        }
    }

    static class Program
    {
        private static byte[] CachedHtmlBytes;

        [STAThread]
        static void Main(string[] args)
        {
            AppStore.Init();

            string runTaskId = null;
            bool daemonMode = false;
            bool noBrowser = false;
            int port = 8787;

            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "--run-task" && i + 1 < args.Length) { runTaskId = args[++i]; }
                    else if (args[i] == "--daemon") { daemonMode = true; }
                    else if (args[i] == "--no-browser") { noBrowser = true; }
                    else if (args[i] == "--port" && i + 1 < args.Length) { int.TryParse(args[++i], out port); }
                }
            }

            // Headless mode for Windows Task Scheduler
            if (!String.IsNullOrEmpty(runTaskId))
            {
                DeleteTask target = null;
                lock (AppStore.SyncLock)
                {
                    target = AppStore.Tasks.FirstOrDefault(x => x.id == runTaskId);
                }
                if (target == null) return;
                ExecutionReport rep = CleanerEngine.EvaluateOrExecuteTask(target, false, DateTime.Now);
                lock (AppStore.SyncLock)
                {
                    DeleteTask t = AppStore.Tasks.FirstOrDefault(x => x.id == runTaskId);
                    if (t != null)
                    {
                        t.last_run_at = rep.executed_at;
                        t.last_run_status = rep.message;
                        AppStore.SaveTasksLocked();
                    }
                }
                AppStore.AddHistory(rep);
                return;
            }

            string url = "http://127.0.0.1:" + port;

            // If already running, just open the desktop window and exit
            try
            {
                using (TcpClient probe = new TcpClient())
                {
                    IAsyncResult ar = probe.BeginConnect(IPAddress.Loopback, port, null, null);
                    if (ar.AsyncWaitHandle.WaitOne(300) && probe.Connected)
                    {
                        if (!daemonMode && !noBrowser) OpenDesktopWindow(url);
                        return;
                    }
                }
            }
            catch { }

            CachedHtmlBytes = DecompressEmbeddedHtml();

            // Background scheduler thread
            Thread schedThread = new Thread(delegate()
            {
                while (true)
                {
                    Thread.Sleep(20000);
                    CheckAndRunDueTasks();
                }
            });
            schedThread.IsBackground = true;
            schedThread.Start();

            // Start pure TcpListener HTTP server on 127.0.0.1 (never needs Admin/URLACL)
            TcpListener listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();

            if (!daemonMode && !noBrowser)
            {
                Thread launcher = new Thread(delegate()
                {
                    Thread.Sleep(350);
                    OpenDesktopWindow(url);
                });
                launcher.IsBackground = true;
                launcher.Start();
            }

            while (true)
            {
                try
                {
                    TcpClient client = listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate(object state)
                    {
                        HandleHttpClient((TcpClient)state);
                    }, client);
                }
                catch { }
            }
        }

        private static void CheckAndRunDueTasks()
        {
            DateTime now = DateTime.Now;
            List<DeleteTask> due = new List<DeleteTask>();
            lock (AppStore.SyncLock)
            {
                foreach (DeleteTask t in AppStore.Tasks)
                {
                    if (CleanerEngine.IsTaskDue(t, now)) due.Add(t);
                }
            }
            foreach (DeleteTask t in due)
            {
                ExecutionReport rep = CleanerEngine.EvaluateOrExecuteTask(t, false, now);
                lock (AppStore.SyncLock)
                {
                    DeleteTask cur = AppStore.Tasks.FirstOrDefault(x => x.id == t.id);
                    if (cur != null)
                    {
                        cur.last_run_at = rep.executed_at;
                        cur.last_run_status = rep.message;
                        AppStore.SaveTasksLocked();
                    }
                }
                AppStore.AddHistory(rep);
            }
        }

        private static void HandleHttpClient(TcpClient client)
        {
            using (client)
            {
                try
                {
                    client.ReceiveTimeout = 10000;
                    client.SendTimeout = 10000;
                    NetworkStream ns = client.GetStream();

                    // Read headers
                    MemoryStream headerBuf = new MemoryStream();
                    byte[] one = new byte[1];
                    int match = 0;
                    while (headerBuf.Length < 65536 && ns.Read(one, 0, 1) == 1)
                    {
                        headerBuf.WriteByte(one[0]);
                        if ((match == 0 && one[0] == '\r') ||
                            (match == 1 && one[0] == '\n') ||
                            (match == 2 && one[0] == '\r') ||
                            (match == 3 && one[0] == '\n'))
                        {
                            match++;
                            if (match == 4) break;
                        }
                        else match = (one[0] == '\r') ? 1 : 0;
                    }

                    string headerText = Encoding.UTF8.GetString(headerBuf.ToArray());
                    string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    if (lines.Length == 0) return;

                    string[] reqParts = lines[0].Split(' ');
                    if (reqParts.Length < 2) return;
                    string method = reqParts[0].ToUpperInvariant();
                    string rawUrl = reqParts[1];

                    int contentLength = 0;
                    for (int i = 1; i < lines.Length; i++)
                    {
                        if (lines[i].StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        {
                            int.TryParse(lines[i].Substring(15).Trim(), out contentLength);
                        }
                    }

                    string body = "";
                    if (contentLength > 0 && contentLength < 20 * 1024 * 1024)
                    {
                        byte[] bodyBytes = new byte[contentLength];
                        int readTotal = 0;
                        while (readTotal < contentLength)
                        {
                            int n = ns.Read(bodyBytes, readTotal, contentLength - readTotal);
                            if (n <= 0) break;
                            readTotal += n;
                        }
                        body = Encoding.UTF8.GetString(bodyBytes, 0, readTotal);
                    }

                    string path = rawUrl;
                    string query = "";
                    int qIdx = rawUrl.IndexOf('?');
                    if (qIdx >= 0)
                    {
                        path = rawUrl.Substring(0, qIdx);
                        query = rawUrl.Substring(qIdx + 1);
                    }

                    RouteRequest(ns, method, path, query, body);
                }
                catch { }
            }
        }

        private static void RouteRequest(NetworkStream ns, string method, string path, string query, string body)
        {
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = 50 * 1024 * 1024;

            if (path == "/" || path == "/index.html")
            {
                SendResponse(ns, "200 OK", "text/html; charset=utf-8", CachedHtmlBytes);
                return;
            }

            if (path == "/api/state")
            {
                Dictionary<string, object> resp = new Dictionary<string, object>();
                lock (AppStore.SyncLock)
                {
                    resp["tasks"] = AppStore.Tasks;
                    resp["history"] = AppStore.History;
                }
                resp["server_time"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                resp["os"] = "windows";
                resp["exe_path"] = Application.ExecutablePath;
                resp["base_dir"] = AppStore.BaseDir;
                SendJson(ns, "200 OK", js.Serialize(resp));
                return;
            }

            if (path == "/api/tasks/save" && method == "POST")
            {
                DeleteTask task = js.Deserialize<DeleteTask>(body);
                if (task == null || String.IsNullOrWhiteSpace(task.folder_path))
                {
                    SendJson(ns, "400 Bad Request", "{\"error\":\"La ruta de la carpeta es obligatoria\"}");
                    return;
                }
                task.folder_path = task.folder_path.Trim();
                if (CleanerEngine.IsDangerousRoot(task.folder_path))
                {
                    SendJson(ns, "400 Bad Request", "{\"error\":\"Por seguridad no se permite seleccionar la raiz del disco (ej. C:\\\\).\"}");
                    return;
                }

                lock (AppStore.SyncLock)
                {
                    if (String.IsNullOrWhiteSpace(task.id))
                    {
                        task.id = "t_" + (DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds.ToString("0");
                        task.created_at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                        AppStore.Tasks.Insert(0, task);
                    }
                    else
                    {
                        int idx = AppStore.Tasks.FindIndex(x => x.id == task.id);
                        if (idx >= 0)
                        {
                            task.created_at = AppStore.Tasks[idx].created_at;
                            task.last_run_at = AppStore.Tasks[idx].last_run_at;
                            task.last_run_status = AppStore.Tasks[idx].last_run_status;
                            AppStore.Tasks[idx] = task;
                        }
                        else
                        {
                            task.created_at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
                            AppStore.Tasks.Insert(0, task);
                        }
                    }
                    AppStore.SaveTasksLocked();
                }

                string winMsg = CleanerEngine.SyncTaskWithWindowsScheduler(task);
                CleanerEngine.EnsureStartupDaemon();

                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["ok"] = true;
                resp["task"] = task;
                resp["win_scheduler"] = winMsg;
                SendJson(ns, "200 OK", js.Serialize(resp));
                return;
            }

            if (path == "/api/tasks/delete" && method == "POST")
            {
                IdRequest req = js.Deserialize<IdRequest>(body);
                if (req != null && !String.IsNullOrEmpty(req.id))
                {
                    lock (AppStore.SyncLock)
                    {
                        DeleteTask found = AppStore.Tasks.FirstOrDefault(x => x.id == req.id);
                        if (found != null)
                        {
                            CleanerEngine.RemoveTaskFromWindowsScheduler(found);
                            AppStore.Tasks.Remove(found);
                            AppStore.SaveTasksLocked();
                        }
                    }
                }
                SendJson(ns, "200 OK", "{\"ok\":true}");
                return;
            }

            if (path == "/api/tasks/simulate" && method == "POST")
            {
                DeleteTask task = js.Deserialize<DeleteTask>(body);
                ExecutionReport rep = CleanerEngine.EvaluateOrExecuteTask(task, true, DateTime.Now);
                AppStore.AddHistory(rep);
                SendJson(ns, "200 OK", js.Serialize(rep));
                return;
            }

            if (path == "/api/tasks/run" && method == "POST")
            {
                IdRequest req = js.Deserialize<IdRequest>(body);
                DeleteTask target = null;
                lock (AppStore.SyncLock)
                {
                    if (req != null) target = AppStore.Tasks.FirstOrDefault(x => x.id == req.id);
                }
                if (target == null)
                {
                    SendJson(ns, "404 Not Found", "{\"error\":\"Tarea no encontrada\"}");
                    return;
                }
                ExecutionReport rep = CleanerEngine.EvaluateOrExecuteTask(target, req.dry_run, DateTime.Now);
                if (!req.dry_run)
                {
                    lock (AppStore.SyncLock)
                    {
                        DeleteTask cur = AppStore.Tasks.FirstOrDefault(x => x.id == target.id);
                        if (cur != null)
                        {
                            cur.last_run_at = rep.executed_at;
                            cur.last_run_status = rep.message;
                            AppStore.SaveTasksLocked();
                        }
                    }
                }
                AppStore.AddHistory(rep);
                SendJson(ns, "200 OK", js.Serialize(rep));
                return;
            }

            if (path == "/api/demo/create" && method == "POST")
            {
                DateTime now = DateTime.Now;
                int count;
                string demoDir = CleanerEngine.CreateDemoFolder(AppStore.BaseDir, now, out count);
                DeleteTask demoTask = new DeleteTask
                {
                    id = "demo_mensual_dia1",
                    name = "Ejemplo: Dia 1 del mes borra .rar/.zip del mes anterior y deja Cierre + Importantes",
                    folder_path = demoDir,
                    enabled = true,
                    schedule_type = "monthly",
                    day_of_month = 1,
                    run_time = "02:00",
                    sync_win_task = true,
                    date_field = "modified",
                    date_rule_type = "prev_month",
                    prev_month_day_from = 1,
                    prev_month_day_to = 31,
                    include_subfolders = true,
                    target_extensions = ".rar, .zip",
                    keep_name_patterns = "*cierre*, *IMPORTANTE*",
                    keep_first_of_month = true,
                    keep_last_of_month = true,
                    created_at = now.ToString("yyyy-MM-dd HH:mm:ss")
                };

                lock (AppStore.SyncLock)
                {
                    AppStore.Tasks.RemoveAll(x => x.id == demoTask.id);
                    AppStore.Tasks.Insert(0, demoTask);
                    AppStore.SaveTasksLocked();
                }

                ExecutionReport preview = CleanerEngine.EvaluateOrExecuteTask(demoTask, true, now);
                AppStore.AddHistory(preview);

                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["ok"] = true;
                resp["demo_dir"] = demoDir;
                resp["files_created"] = count;
                resp["task"] = demoTask;
                resp["preview"] = preview;
                SendJson(ns, "200 OK", js.Serialize(resp));
                return;
            }

            if (path == "/api/fs/browse")
            {
                string reqPath = GetQueryParam(query, "path");
                if (String.IsNullOrWhiteSpace(reqPath) || !Directory.Exists(reqPath))
                    reqPath = AppStore.BaseDir;

                string clean = Path.GetFullPath(reqPath);
                List<Dictionary<string, string>> dirs = new List<Dictionary<string, string>>();
                try
                {
                    string[] subDirs = Directory.GetDirectories(clean);
                    Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);
                    foreach (string d in subDirs)
                    {
                        string name = Path.GetFileName(d);
                        if (String.IsNullOrEmpty(name) || name.StartsWith(".")) continue;
                        Dictionary<string, string> entry = new Dictionary<string, string>();
                        entry["name"] = name;
                        entry["path"] = d;
                        dirs.Add(entry);
                    }
                }
                catch { }

                DirectoryInfo parentInfo = Directory.GetParent(clean);
                string parentPath = parentInfo != null ? parentInfo.FullName : "";

                List<string> drives = new List<string>();
                foreach (DriveInfo drv in DriveInfo.GetDrives())
                {
                    try { if (drv.IsReady) drives.Add(drv.Name); } catch { }
                }

                Dictionary<string, object> resp = new Dictionary<string, object>();
                resp["current_path"] = clean;
                resp["parent_path"] = parentPath;
                resp["drives"] = drives;
                resp["directories"] = dirs;
                SendJson(ns, "200 OK", js.Serialize(resp));
                return;
            }

            SendJson(ns, "404 Not Found", "{\"error\":\"Ruta no encontrada\"}");
        }

        private static string GetQueryParam(string query, string key)
        {
            if (String.IsNullOrEmpty(query)) return "";
            foreach (string part in query.Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0 && part.Substring(0, eq) == key)
                {
                    return Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                }
            }
            return "";
        }

        private static void SendJson(NetworkStream ns, string status, string json)
        {
            SendResponse(ns, status, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(json));
        }

        private static void SendResponse(NetworkStream ns, string status, string contentType, byte[] body)
        {
            string headers = "HTTP/1.1 " + status + "\r\n" +
                             "Content-Type: " + contentType + "\r\n" +
                             "Content-Length: " + body.Length + "\r\n" +
                             "Cache-Control: no-cache\r\n" +
                             "Connection: close\r\n\r\n";
            byte[] headerBytes = Encoding.ASCII.GetBytes(headers);
            ns.Write(headerBytes, 0, headerBytes.Length);
            ns.Write(body, 0, body.Length);
            ns.Flush();
        }

        private static void OpenDesktopWindow(string url)
        {
            string[] appBrowsers = new string[]
            {
                @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Microsoft\Edge\Application\msedge.exe",
                @"C:\Program Files\Google\Chrome\Application\chrome.exe",
                @"C:\Program Files (x86)\Google\Chrome\Application\chrome.exe"
            };
            foreach (string b in appBrowsers)
            {
                if (File.Exists(b))
                {
                    try
                    {
                        Process.Start(b, "--app=" + url + " --window-size=1260,840");
                        return;
                    }
                    catch { }
                }
            }
            try { Process.Start(url); } catch { }
        }

        private static byte[] DecompressEmbeddedHtml()
        {
            byte[] gz = Convert.FromBase64String(EMBEDDED_UI_GZIP_B64);
            using (MemoryStream input = new MemoryStream(gz))
            using (GZipStream gzip = new GZipStream(input, CompressionMode.Decompress))
            using (MemoryStream output = new MemoryStream())
            {
                gzip.CopyTo(output);
                return output.ToArray();
            }
        }

        private const string EMBEDDED_UI_GZIP_B64 = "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";
    }
}
