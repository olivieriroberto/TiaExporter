using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace TiaOpennessExporterWinForms.Openness
{
    /// <summary>
    /// Servizio Git per versioning automatico dei progetti TIA Portal.
    /// Gestisce repository locali e sincronizzazione con remote (GitHub/GitLab).
    /// </summary>
    public static class GitService
    {
        public sealed class GitResult
        {
            public int ExitCode { get; set; }
            public string StdOut { get; set; }
            public string StdErr { get; set; }
            public bool Ok => ExitCode == 0;
        }

        /// <summary>
        /// Verifica se una cartella � un repository Git (contiene .git)
        /// </summary>
        public static bool IsGitRepo(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            return Directory.Exists(Path.Combine(dir, ".git"));
        }

        /// <summary>
        /// Esegue un comando git arbitrario
        /// </summary>
        public static GitResult Run(string workingDir, string args, int timeoutMs = 600000)
        {
            if (string.IsNullOrWhiteSpace(workingDir))
                throw new ArgumentException("workingDir is empty", nameof(workingDir));

            var psi = new ProcessStartInfo
            {
                FileName = "git",
                Arguments = args,
                WorkingDirectory = workingDir,
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            using (var p = new Process { StartInfo = psi })
            {
                p.Start();
                string so = p.StandardOutput.ReadToEnd();
                string se = p.StandardError.ReadToEnd();

                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    return new GitResult
                    {
                        ExitCode = -1,
                        StdOut = so,
                        StdErr = "TIMEOUT: git " + args + Environment.NewLine + se
                    };
                }

                return new GitResult { ExitCode = p.ExitCode, StdOut = so, StdErr = se };
            }
        }

        // ===============================
        // COMANDI BASE REPOSITORY
        // ===============================

        /// <summary>
        /// Inizializza un nuovo repository Git
        /// </summary>
        public static GitResult InitRepo(string dir)
        {
            Directory.CreateDirectory(dir);
            return Run(dir, "init");
        }

        /// <summary>
        /// Configura l'URL del repository remoto (GitHub/GitLab/Bitbucket)
        /// </summary>
        public static GitResult SetRemote(string dir, string remoteName, string remoteUrl)
        {
            var check = Run(dir, $"remote get-url {remoteName}");
            if (check.Ok)
                return Run(dir, $"remote set-url {remoteName} \"{remoteUrl}\"");
            return Run(dir, $"remote add {remoteName} \"{remoteUrl}\"");
        }

        /// <summary>
        /// Scarica informazioni dal remote senza modificare file locali
        /// </summary>
        public static GitResult Fetch(string dir, string remoteName = "origin")
        {
            return Run(dir, $"fetch {remoteName} --prune");
        }

        /// <summary>
        /// Scarica e integra modifiche dal remote (fetch + merge)
        /// ATTENZIONE: Pu� sovrascrivere file locali!
        /// </summary>
        public static GitResult Pull(string dir, string remoteName, string branch)
        {
            return Run(dir, $"pull {remoteName} \"{branch}\"");
        }

        /// <summary>
        /// Mostra lo stato dei file (modificati, aggiunti, cancellati)
        /// </summary>
        public static GitResult Status(string dir)
        {
            return Run(dir, "status --porcelain=v1 -b");
        }

        /// <summary>
        /// Aggiunge tutti i file modificati allo staging
        /// </summary>
        public static GitResult AddAll(string dir)
        {
            return Run(dir, "add -A");
        }

        /// <summary>
        /// Crea un commit con un messaggio
        /// </summary>
        public static GitResult Commit(string dir, string message)
        {
            return Run(dir, $"commit -m \"{message}\"");
        }

        /// <summary>
        /// Invia commit locali al repository remoto
        /// </summary>
        public static GitResult Push(string dir, string remoteName, string branch)
        {
            return Run(dir, $"push {remoteName} \"{branch}\"");
        }

        // ===============================
        // BRANCH E CHECKOUT
        // ===============================

        /// <summary>
        /// Lista i branch locali
        /// </summary>
        public static GitResult ListLocalBranches(string dir)
        {
            return Run(dir, "branch --format=\"%(refname:short)\"");
        }

        /// <summary>
        /// Lista i branch remoti
        /// </summary>
        public static GitResult ListRemoteBranches(string dir)
        {
            return Run(dir, "branch -r --format=\"%(refname:short)\"");
        }

        /// <summary>
        /// Ottiene il nome del branch corrente
        /// </summary>
        public static string GetCurrentBranch(string dir)
        {
            var result = Run(dir, "branch --show-current");
            return result.Ok ? result.StdOut.Trim() : "main";
        }

        /// <summary>
        /// Checkout di un branch (locale o remoto con tracking)
        /// </summary>
        public static GitResult CheckoutOrTrackRemote(string dir, string branchOrRemoteBranch)
        {
            if (string.IsNullOrWhiteSpace(branchOrRemoteBranch))
                return new GitResult { ExitCode = 1, StdErr = "Branch is empty." };

            if (branchOrRemoteBranch.Contains("/"))
            {
                var parts = branchOrRemoteBranch.Split(new[] { '/' }, 2);
                if (parts.Length == 2)
                {
                    var local = parts[1];
                    var locals = ParseLines(ListLocalBranches(dir));
                    if (!locals.Contains(local, StringComparer.Ordinal))
                        return Run(dir, $"checkout -b \"{local}\" --track \"{branchOrRemoteBranch}\"");
                    return Run(dir, $"checkout \"{local}\"");
                }
            }

            return Run(dir, $"checkout \"{branchOrRemoteBranch}\"");
        }

        // ===============================
        // UTILIT�
        // ===============================

        /// <summary>
        /// Converte output multi-linea in lista di stringhe
        /// </summary>
        public static List<string> ParseLines(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return new List<string>();
            return text
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(x => x.Trim())
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .ToList();
        }

        public static List<string> ParseLines(GitResult r)
        {
            return ParseLines(r?.StdOut);
        }

        /// <summary>
        /// Verifica se ci sono modifiche non committate
        /// </summary>
        public static bool HasChanges(string dir)
        {
            var statusResult = Status(dir);
            if (!statusResult.Ok) return false;

            var lines = ParseLines(statusResult);
            return lines.Count > 0 && !lines.All(l => l.StartsWith("##"));
        }

        // ===============================
        // DIFF E CONFRONTI
        // ===============================

        /// <summary>
        /// Lista i file diversi tra HEAD locale e branch remoto
        /// </summary>
        public static GitResult DiffNameOnlyVsRemote(string dir, string remoteBranch)
        {
            return Run(dir, $"diff --name-only HEAD..{remoteBranch}");
        }

        /// <summary>
        /// Conta commit ahead/behind rispetto al remote
        /// Output: "N M" dove N=ahead, M=behind
        /// </summary>
        public static GitResult AheadBehind(string dir, string remoteBranch)
        {
            return Run(dir, $"rev-list --left-right --count HEAD...{remoteBranch}");
        }

        // ===============================
        // COMMIT AUTOMATICO CON TIMESTAMP
        // ===============================

        /// <summary>
        /// Crea un commit automatico con timestamp e nome utente.
        /// Usato dopo ogni export TIA per salvare lo stato.
        /// </summary>
        public static GitResult AutoCommit(string dir, string userName, string description = "")
        {
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            string message = string.IsNullOrWhiteSpace(description)
                ? $"[{userName}] TIA Export automatico - {timestamp}"
                : $"[{userName}] {description} - {timestamp}";

            var addResult = AddAll(dir);
            if (!addResult.Ok) return addResult;

            return Commit(dir, message);
        }

        // ===============================
        // CRONOLOGIA COMMIT
        // ===============================

        /// <summary>
        /// Ottiene la cronologia dei commit in formato parsabile.
        /// Output: hash|autore|data|messaggio (uno per riga)
        /// </summary>
        public static GitResult GetCommitLog(string dir, int maxCount = 50)
        {
            string format = "--pretty=format:%h|%an|%ad|%s";
            string dateFormat = "--date=format:%Y-%m-%d %H:%M:%S";  // ✅ FIX: Aggiunto :S per secondi
            return Run(dir, $"log {format} {dateFormat} -n {maxCount}");
        }

        /// <summary>
        /// Classe per rappresentare un commit in modo strutturato
        /// </summary>
        public sealed class CommitInfo
        {
            public string Hash { get; set; }
            public string Author { get; set; }
            public string Date { get; set; }
            public string Message { get; set; }

            public override string ToString()
            {
                return $"[{Hash}] {Date} - {Author}: {Message}";
            }
        }

        /// <summary>
        /// Ottiene la cronologia in formato strutturato
        /// </summary>
        public static List<CommitInfo> GetCommitHistory(string dir, int maxCount = 50)
        {
            var result = new List<CommitInfo>();
            var logResult = GetCommitLog(dir, maxCount);

            if (!logResult.Ok) return result;

            foreach (var line in ParseLines(logResult))
            {
                var parts = line.Split('|');
                if (parts.Length >= 4)
                {
                    result.Add(new CommitInfo
                    {
                        Hash = parts[0],
                        Author = parts[1],
                        Date = parts[2],
                        Message = parts[3]
                    });
                }
            }

            return result;
        }
    }
}