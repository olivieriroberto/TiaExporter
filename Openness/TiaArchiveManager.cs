using System;
using System.IO;
using System.IO.Compression;  // ← AGGIUNTO per ZIP
using System.Linq;

namespace TiaOpennessExporterWinForms.Openness
{
    /// <summary>
    /// Gestisce gli archivi TIA Portal (.zap) in un branch Git separato.
    /// Branch "tia-binaries" contiene file .zap per permettere ai colleghi di scaricare progetti completi.
    /// </summary>
    public static class TiaArchiveManager
    {
        private const string BINARY_BRANCH = "tia-binaries";

        public class ArchiveInfo
        {
            public string FileName { get; set; }
            public string FullPath { get; set; }
            public long SizeBytes { get; set; }
            public DateTime Timestamp { get; set; }
            public string Hash { get; set; }

            public string SizeMB => $"{SizeBytes / 1024.0 / 1024.0:F1} MB";
        }

        /// <summary>
        /// Crea archivio .zap del progetto TIA e lo committa nel branch "tia-binaries"
        /// </summary>
        /// <summary>
        /// Crea solo l'archivio senza commit/push
        /// </summary>
        public static (bool Ok, string ArchivePath, string Error) CreateArchiveOnly(
            string projectPath,
            string outputDir,
            Action<string> log = null)
        {
            if (log == null) log = _ => { };

            log($"DEBUG: projectPath = '{projectPath}'");
            log($"DEBUG: File.Exists? {File.Exists(projectPath)}");
            log($"DEBUG: Directory.Exists? {Directory.Exists(projectPath)}");

            if (!File.Exists(projectPath) && !Directory.Exists(projectPath))
                return (false, null, "Project not found");

            string ext = Path.GetExtension(projectPath);
            string projectName = Path.GetFileNameWithoutExtension(projectPath);
            string projectNumber = "Unknown";

            var match = System.Text.RegularExpressions.Regex.Match(projectName, @"\b(\d{5})\b");
            if (match.Success)
            {
                projectNumber = match.Groups[1].Value;
            }

            string archiveFileName = $"Project_{projectNumber}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}";
            string archiveExt = ".zap" + ext.Substring(3);
            string archivePath = Path.Combine(outputDir, archiveFileName + archiveExt);

            try
            {
                log($"Creating TIA archive backup...");

                bool isModernTia = ext.Equals(".ap18", StringComparison.OrdinalIgnoreCase) ||
                                   ext.Equals(".ap19", StringComparison.OrdinalIgnoreCase) ||
                                   ext.Equals(".ap20", StringComparison.OrdinalIgnoreCase);

                bool isDirectory = isModernTia;

                if (isDirectory)
                {
                    string folderToCompress = projectPath;

                    if (File.Exists(projectPath) && !Directory.Exists(projectPath))
                    {
                        string parentDir = Path.GetDirectoryName(projectPath);
                        log($"DEBUG: Stub file detected, using parent folder: {parentDir}");
                        folderToCompress = parentDir;
                    }

                    if (Directory.Exists(folderToCompress))
                    {
                        var files = Directory.GetFiles(folderToCompress, "*.*", SearchOption.AllDirectories);
                        long totalSize = files.Sum(f => new FileInfo(f).Length);
                        log($"DEBUG: Source folder '{folderToCompress}' contains {files.Length} files, total: {totalSize / 1024.0 / 1024.0:F1} MB");
                    }

                    log($"Compressing project folder (this may take a few minutes)...");

                    if (File.Exists(archivePath))
                        File.Delete(archivePath);

                    CreateZipSkipLockedFiles(folderToCompress, archivePath, log);
                    log($"Compression completed");
                }
                else if (File.Exists(projectPath))
                {
                    log($"DEBUG: Treating as single file, copying...");
                    File.Copy(projectPath, archivePath, true);
                }

                var fileInfo = new FileInfo(archivePath);
                log($"Archive created: {Path.GetFileName(archivePath)} ({fileInfo.Length / 1024.0 / 1024.0:F1} MB)");
                log($"Archive saved in: {archivePath}");

                return (true, archivePath, null);
            }
            catch (Exception ex)
            {
                log($"ERROR: Archive failed - {ex.Message}");
                return (false, null, ex.Message);
            }
        }

        /// <summary>
        /// Committa un archivio esistente nel branch tia-binaries
        /// </summary>
        public static GitService.GitResult CommitArchive(
            string archivePath,
            string repoDir,
            string commitMessage,
            Action<string> log = null)
        {
            if (log == null) log = _ => { };

            if (!File.Exists(archivePath))
                return new GitService.GitResult { ExitCode = 1, StdErr = "Archive file not found" };

            if (!GitService.IsGitRepo(repoDir))
                return new GitService.GitResult { ExitCode = 1, StdErr = "Not a Git repository" };

            string currentBranch = null;
            string archiveFileName = Path.GetFileName(archivePath);

            try
            {
                currentBranch = GitService.GetCurrentBranch(repoDir);

                // Verifica se branch esiste
                var branchExists = GitService.Run(repoDir, $"rev-parse --verify {BINARY_BRANCH}");

                if (!branchExists.Ok)
                {
                    // Crea branch vuoto
                    log($"Creating branch '{BINARY_BRANCH}'...");
                    var create = GitService.Run(repoDir, $"checkout --orphan {BINARY_BRANCH}");
                    if (!create.Ok) return create;

                    GitService.Run(repoDir, "rm -rf --cached .");
                }
                else
                {
                    // Checkout branch
                    log($"Switching to branch '{BINARY_BRANCH}'...");
                    var checkout = GitService.Run(repoDir, $"checkout {BINARY_BRANCH}");
                    if (!checkout.Ok) return checkout;

                    // ⚠️ IMPORTANTE: Rimuovi SUBITO tutti i file dalla working directory
                    // tranne quello che stiamo committando
                    log($"Cleaning old archives from working directory...");
                    var files = Directory.GetFiles(repoDir, "*.zap*");
                    foreach (var file in files)
                    {
                        try
                        {
                            if (Path.GetFileName(file) != archiveFileName)
                            {
                                File.Delete(file);
                                log($"   Removed {Path.GetFileName(file)}");
                            }
                        }
                        catch { }
                    }
                }

                // Copia il file archivio
                string destPath = Path.Combine(repoDir, archiveFileName);
                if (Path.GetFullPath(archivePath) != Path.GetFullPath(destPath))
                {
                    File.Copy(archivePath, destPath, true);
                }

                // Add e commit
                log($"Adding {archiveFileName}...");
                var add = GitService.Run(repoDir, $"add -f \"{archiveFileName}\"");
                if (!add.Ok)
                {
                    GitService.Run(repoDir, $"checkout -f {currentBranch}");
                    return add;
                }

                log($"Committing...");
                var commit = GitService.Run(repoDir, $"commit -m \"{commitMessage}\"");

                // Torna al branch originale
                log($"Returning to {currentBranch}...");
                GitService.Run(repoDir, $"checkout -f {currentBranch}");

                if (commit.Ok)
                    log($"✓ Committed to '{BINARY_BRANCH}'");

                return commit;
            }
            catch (Exception ex)
            {
                log($"ERROR: {ex.Message}");

                if (currentBranch != null)
                {
                    try { GitService.Run(repoDir, $"checkout -f {currentBranch}"); } catch { }
                }

                return new GitService.GitResult { ExitCode = 1, StdErr = ex.Message };
            }
        }

        public static GitService.GitResult ArchiveAndCommit(
            string projectPath,
            string repoDir,
            string userName,
            Action<string> log = null)
        {
            if (log == null) log = _ => { };

            // DEBUG: Mostra info sul path
            log($"DEBUG: projectPath = '{projectPath}'");
            log($"DEBUG: File.Exists? {File.Exists(projectPath)}");
            log($"DEBUG: Directory.Exists? {Directory.Exists(projectPath)}");

            try
            {
                var attrs = File.GetAttributes(projectPath);
                log($"DEBUG: Attributes = {attrs}");
                log($"DEBUG: Is Directory? {(attrs & FileAttributes.Directory) == FileAttributes.Directory}");
            }
            catch (Exception ex)
            {
                log($"DEBUG: GetAttributes failed: {ex.Message}");
            }

            // FIX: Controlla sia file che cartelle
            if (!File.Exists(projectPath) && !Directory.Exists(projectPath))
                return new GitService.GitResult { ExitCode = 1, StdErr = "Project not found" };

            if (!GitService.IsGitRepo(repoDir))
                return new GitService.GitResult { ExitCode = 1, StdErr = "Not a Git repository" };

            string ext = Path.GetExtension(projectPath);

            // Estrai numero progetto dal nome file per un archivio più leggibile
            // Es: "TR2000_21986_v3.04.10_V20.ap20" → "Project_21986"
            string projectName = Path.GetFileNameWithoutExtension(projectPath);
            string projectNumber = "Unknown";

            // Cerca un numero a 5 cifre nel nome (tipicamente il numero progetto)
            // Prova vari pattern: _21986_, 21986_, _21986, o 21986 standalone
            var match = System.Text.RegularExpressions.Regex.Match(projectName, @"[_\s]?(\d{5})[_\s]?");
            if (!match.Success)
            {
                // Fallback: cerca qualsiasi sequenza di 5 cifre
                match = System.Text.RegularExpressions.Regex.Match(projectName, @"(\d{5})");
            }
            if (match.Success)
            {
                projectNumber = match.Groups[1].Value;
            }

            string archiveFileName = $"Project_{projectNumber}_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}";
            string archiveExt = ".zap" + ext.Substring(3); // .ap20 → .zap20
            string archivePath = Path.Combine(repoDir, archiveFileName + archiveExt);

            try
            {
                log($"Creating TIA archive backup...");

                // FIX CRITICO: TIA V18+ usa cartelle .ap18/.ap19/.ap20 che Windows mostra come FILE!
                // Se l'estensione è .ap18 o superiore, trattalo SEMPRE come cartella
                bool isModernTia = ext.Equals(".ap18", StringComparison.OrdinalIgnoreCase) ||
                                   ext.Equals(".ap19", StringComparison.OrdinalIgnoreCase) ||
                                   ext.Equals(".ap20", StringComparison.OrdinalIgnoreCase);

                bool isDirectory = false;

                if (isModernTia)
                {
                    // TIA V18+ SEMPRE cartella, anche se Windows dice che è un file
                    log($"DEBUG: Modern TIA project detected (.ap18+), treating as directory");
                    isDirectory = true;
                }
                else
                {
                    // Per versioni vecchie, controlla davvero
                    try
                    {
                        var attrs = File.GetAttributes(projectPath);
                        isDirectory = (attrs & FileAttributes.Directory) == FileAttributes.Directory;
                    }
                    catch
                    {
                        isDirectory = Directory.Exists(projectPath);
                    }
                }

                log($"DEBUG: Detected as directory? {isDirectory}");

                if (isDirectory)
                {
                    // Comprimi la CARTELLA, non il file stub
                    string folderToCompress = projectPath;

                    // FIX CRITICO: Il file .ap20 è DENTRO la cartella del progetto!
                    // La struttura è:
                    // C:\...\TR2000_21986_v3.04.10_V20\              ← CARTELLA VERA
                    //   └── TR2000_21986_v3.04.10_V20.ap20          ← File marker
                    //   └── System\
                    //   └── IM0.zip
                    //   └── ...

                    if (File.Exists(projectPath) && !Directory.Exists(projectPath))
                    {
                        // È uno stub file - la cartella è il PARENT!
                        string parentDir = Path.GetDirectoryName(projectPath);
                        log($"DEBUG: Stub file detected, using parent folder: {parentDir}");
                        folderToCompress = parentDir;
                    }

                    // DEBUG: Conta i file
                    try
                    {
                        if (Directory.Exists(folderToCompress))
                        {
                            var files = Directory.GetFiles(folderToCompress, "*.*", SearchOption.AllDirectories);
                            long totalSize = files.Sum(f => new FileInfo(f).Length);
                            log($"DEBUG: Source folder '{folderToCompress}' contains {files.Length} files, total: {totalSize / 1024.0 / 1024.0:F1} MB");
                        }
                        else
                        {
                            log($"ERROR: Folder does not exist: {folderToCompress}");
                            return new GitService.GitResult
                            {
                                ExitCode = 1,
                                StdErr = $"Folder not found: {folderToCompress}"
                            };
                        }
                    }
                    catch (Exception ex)
                    {
                        log($"DEBUG: Could not scan folder: {ex.Message}");
                    }

                    log($"Compressing project folder (this may take a few minutes)...");

                    if (File.Exists(archivePath))
                        File.Delete(archivePath);

                    try
                    {
                        // ✅ FIX: Non possiamo usare ZipFile.CreateFromDirectory perché non può skipare file locked
                        // Creiamo manualmente lo ZIP per gestire file in uso (come .ap20 aperto da TIA)
                        CreateZipSkipLockedFiles(folderToCompress, archivePath, log);
                    }
                    catch (Exception zipEx)
                    {
                        log($"ERROR: Compression failed: {zipEx.Message}");
                        return new GitService.GitResult
                        {
                            ExitCode = 1,
                            StdErr = zipEx.Message
                        };
                    }

                    log($"Compression completed");
                }
                else if (File.Exists(projectPath))
                {
                    // È un file singolo (TIA V15-V17)
                    log($"DEBUG: Treating as single file, copying...");
                    File.Copy(projectPath, archivePath, true);
                }
                else
                {
                    return new GitService.GitResult
                    {
                        ExitCode = 1,
                        StdErr = $"Project not found: {projectPath}"
                    };
                }

                var fileInfo = new FileInfo(archivePath);
                log($"Archive created: {Path.GetFileName(archivePath)} ({fileInfo.Length / 1024.0 / 1024.0:F1} MB)");

                // WARNING se troppo piccolo
                if (fileInfo.Length < 1024 * 1024)
                {
                    log($"WARNING: Archive is suspiciously small! ({fileInfo.Length} bytes)");
                    log($"This usually means the source was empty or the path was wrong.");
                    log($"TIP: Try manually entering the folder path instead of using Browse.");
                }

                // Switch a branch tia-binaries
                var currentBranch = GitService.GetCurrentBranch(repoDir);

                // Crea branch se non esiste
                var checkBranch = GitService.Run(repoDir, $"rev-parse --verify {BINARY_BRANCH}");
                if (!checkBranch.Ok)
                {
                    log($"Creating branch '{BINARY_BRANCH}'...");
                    var createBranch = GitService.Run(repoDir, $"checkout --orphan {BINARY_BRANCH}");
                    if (!createBranch.Ok)
                        return createBranch;

                    GitService.Run(repoDir, "rm -rf .");
                }
                else
                {
                    var checkout = GitService.Run(repoDir, $"checkout {BINARY_BRANCH}");
                    if (!checkout.Ok)
                        return checkout;
                }

                // Aggiungi solo il file .zap
                var add = GitService.Run(repoDir, $"add \"{Path.GetFileName(archivePath)}\"");
                if (!add.Ok)
                    return add;

                // Commit
                var commit = GitService.Run(repoDir,
                    $"commit -m \"[{userName}] TIA Archive - {DateTime.Now:yyyy-MM-dd HH:mm}\"");

                // Torna al branch originale
                GitService.Run(repoDir, $"checkout {currentBranch}");

                if (commit.Ok)
                    log($"Archive committed to branch '{BINARY_BRANCH}'");

                // ✅ MANTIENI l'archivio nella cartella di export (non cancellarlo!)
                // L'archivio rimane sia nel branch Git che fisicamente nella cartella
                log($"Archive saved in: {archivePath}");

                // try { File.Delete(archivePath); } catch { } // COMMENTATO - manteniamo il file!

                return commit;
            }
            catch (Exception ex)
            {
                log($"ERROR: Archive failed - {ex.Message}");
                return new GitService.GitResult
                {
                    ExitCode = 1,
                    StdErr = ex.Message
                };
            }
        }

        /// <summary>
        /// Lista tutti gli archivi disponibili nel branch tia-binaries
        /// </summary>
        public static System.Collections.Generic.List<ArchiveInfo> ListAvailableArchives(
            string repoDir,
            Action<string> log = null)
        {
            var result = new System.Collections.Generic.List<ArchiveInfo>();

            if (!GitService.IsGitRepo(repoDir))
                return result;

            var currentBranch = GitService.GetCurrentBranch(repoDir);

            try
            {
                // Checkout branch binaries
                var checkout = GitService.Run(repoDir, $"checkout {BINARY_BRANCH}");
                if (!checkout.Ok)
                {
                    log?.Invoke($"Branch '{BINARY_BRANCH}' does not exist yet");
                    return result;
                }

                // Lista file .zap
                var files = Directory.GetFiles(repoDir, "*.zap*", SearchOption.TopDirectoryOnly);

                foreach (var file in files.OrderByDescending(f => new FileInfo(f).LastWriteTime))
                {
                    var fi = new FileInfo(file);

                    // Ottieni hash commit per questo file
                    var hashResult = GitService.Run(repoDir, $"log -1 --format=%H -- \"{fi.Name}\"");
                    string hash = hashResult.Ok ? hashResult.StdOut.Trim() : "";

                    result.Add(new ArchiveInfo
                    {
                        FileName = fi.Name,
                        FullPath = fi.FullName,
                        SizeBytes = fi.Length,
                        Timestamp = fi.LastWriteTime,
                        Hash = hash.Substring(0, Math.Min(8, hash.Length))
                    });
                }
            }
            finally
            {
                // Torna al branch originale
                GitService.Run(repoDir, $"checkout {currentBranch}");
            }

            return result;
        }

        /// <summary>
        /// Scarica l'archivio più recente dal branch tia-binaries
        /// </summary>
        public static string DownloadLatestArchive(
            string repoDir,
            string destinationDir,
            Action<string> log = null)
        {
            if (log == null) log = _ => { };

            if (!GitService.IsGitRepo(repoDir))
            {
                log("ERROR: Not a Git repository");
                return null;
            }

            Directory.CreateDirectory(destinationDir);

            var currentBranch = GitService.GetCurrentBranch(repoDir);

            try
            {
                log($"Switching to branch '{BINARY_BRANCH}'...");
                var checkout = GitService.Run(repoDir, $"checkout {BINARY_BRANCH}");
                if (!checkout.Ok)
                {
                    log($"ERROR: Branch '{BINARY_BRANCH}' not found. No archives available.");
                    return null;
                }

                // Trova file .zap più recente
                var files = Directory.GetFiles(repoDir, "*.zap*", SearchOption.TopDirectoryOnly);
                if (files.Length == 0)
                {
                    log("ERROR: No archives found in repository");
                    return null;
                }

                var latestFile = files
                    .Select(f => new FileInfo(f))
                    .OrderByDescending(f => f.LastWriteTime)
                    .First();

                string destPath = Path.Combine(destinationDir, latestFile.Name);

                log($"Copying archive: {latestFile.Name} ({latestFile.Length / 1024 / 1024} MB)");
                File.Copy(latestFile.FullName, destPath, true);

                log($"✓ Archive downloaded to: {destPath}");
                return destPath;
            }
            catch (Exception ex)
            {
                log($"ERROR: Download failed - {ex.Message}");
                return null;
            }
            finally
            {
                // Torna al branch originale
                GitService.Run(repoDir, $"checkout {currentBranch}");
            }
        }

        /// <summary>
        /// Push del branch tia-binaries al remote
        /// </summary>
        public static GitService.GitResult PushArchives(string repoDir, Action<string> log = null)
        {
            if (log == null) log = _ => { };

            log($"Pushing branch '{BINARY_BRANCH}' to remote...");

            var currentBranch = GitService.GetCurrentBranch(repoDir);

            try
            {
                GitService.Run(repoDir, $"checkout {BINARY_BRANCH}");

                // FIX: Prova push, se fallisce fai pull prima
                var pushResult = GitService.Run(repoDir, $"push origin {BINARY_BRANCH}");

                if (!pushResult.Ok && pushResult.StdErr.Contains("rejected"))
                {
                    log("⚠️ Push rejected - pulling remote changes first...");

                    var pullResult = GitService.Run(repoDir,
                        $"pull origin {BINARY_BRANCH} --allow-unrelated-histories");

                    if (pullResult.Ok)
                    {
                        log("Retrying push...");
                        pushResult = GitService.Run(repoDir, $"push origin {BINARY_BRANCH}");
                    }
                }

                return pushResult;
            }
            finally
            {
                GitService.Run(repoDir, $"checkout {currentBranch}");
            }
        }

        /// <summary>
        /// Pull del branch tia-binaries dal remote
        /// </summary>
        public static GitService.GitResult PullArchives(string repoDir, Action<string> log = null)
        {
            if (log == null) log = _ => { };

            var currentBranch = GitService.GetCurrentBranch(repoDir);

            try
            {
                GitService.Run(repoDir, $"checkout {BINARY_BRANCH}");
                log($"Pulling branch '{BINARY_BRANCH}' from remote...");
                return GitService.Pull(repoDir, "origin", BINARY_BRANCH);
            }
            finally
            {
                GitService.Run(repoDir, $"checkout {currentBranch}");
            }
        }

        /// <summary>
        /// Crea uno ZIP comprimendo una cartella usando una copia temporanea per gestire file locked
        /// </summary>
        private static void CreateZipSkipLockedFiles(string sourceFolder, string zipPath, Action<string> log)
        {
            if (!Directory.Exists(sourceFolder))
                throw new DirectoryNotFoundException($"Source folder not found: {sourceFolder}");

            log($"📦 Compressing directly from source folder...");
            log($"⚠️ Note: If TIA Portal is running, some files may be incomplete");

            try
            {
                // Comprimi direttamente dalla sorgente
                // Usa massima compressione (come TIA Portal)
                using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    var files = Directory.GetFiles(sourceFolder, "*.*", SearchOption.AllDirectories);
                    foreach (var file in files)
                    {
                        try
                        {
                            string relativePath = file.Substring(sourceFolder.Length + 1);
                            archive.CreateEntryFromFile(file, relativePath, CompressionLevel.Optimal);
                        }
                        catch (Exception ex)
                        {
                            log($"⚠️ Could not add {Path.GetFileName(file)}: {ex.Message}");
                        }
                    }
                }

                var zipInfo = new FileInfo(zipPath);
                log($"✓ Archive created: {zipInfo.Length / 1024.0 / 1024.0:F1} MB");
            }
            catch (Exception ex)
            {
                log($"❌ Compression failed: {ex.Message}");
                throw;
            }
        }

        /// <summary>
        /// Copia ricorsivamente una directory, gestendo i file locked tramite FileShare.ReadWrite
        /// </summary>
        private static void CopyDirectoryWithLockedFiles(
            string sourceDir,
            string destDir,
            ref int totalFiles,
            ref int copiedFiles,
            ref int skippedFiles,
            Action<string> log)
        {
            Directory.CreateDirectory(destDir);

            // Copia tutti i file nella directory corrente
            foreach (var sourceFile in Directory.GetFiles(sourceDir))
            {
                totalFiles++;
                string fileName = Path.GetFileName(sourceFile);
                string destFile = Path.Combine(destDir, fileName);

                bool success = false;
                int attempts = 0;
                int maxAttempts = 3;

                while (!success && attempts < maxAttempts)
                {
                    attempts++;

                    try
                    {
                        // Prova diversi metodi in ordine
                        if (attempts == 1)
                        {
                            // Tentativo 1: FileShare.ReadWrite con buffer grande
                            using (var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920))
                            using (var dest = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
                            {
                                source.CopyTo(dest, 81920);
                            }
                        }
                        else if (attempts == 2)
                        {
                            // Tentativo 2: Aspetta un po' e riprova
                            System.Threading.Thread.Sleep(500);
                            File.Copy(sourceFile, destFile, true);
                        }
                        else
                        {
                            // Tentativo 3: Apri con Delete share (per file molto locked)
                            using (var source = new FileStream(sourceFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920))
                            using (var dest = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
                            {
                                source.CopyTo(dest, 81920);
                            }
                        }

                        // Verifica che il file copiato abbia la stessa dimensione
                        var sourceInfo = new FileInfo(sourceFile);
                        var destInfo = new FileInfo(destFile);

                        // DEBUG: Log per file grandi
                        if (sourceInfo.Length > 1024 * 1024) // > 1MB
                        {
                            log($"📋 Copied {fileName}: {sourceInfo.Length:N0} bytes → {destInfo.Length:N0} bytes");
                        }

                        if (destInfo.Length == sourceInfo.Length)
                        {
                            success = true;
                            copiedFiles++;
                        }
                        else
                        {
                            log($"❌ SIZE MISMATCH {fileName}: SOURCE={sourceInfo.Length:N0} DEST={destInfo.Length:N0}");
                            if (attempts < maxAttempts)
                            {
                                File.Delete(destFile);
                                System.Threading.Thread.Sleep(1000);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        if (attempts >= maxAttempts)
                        {
                            skippedFiles++;
                            log($"⚠️ Failed to copy {fileName} after {maxAttempts} attempts: {ex.Message}");
                        }
                        else
                        {
                            System.Threading.Thread.Sleep(1000);
                        }
                    }
                }
            }

            // Ricorsione sulle sottodirectory
            foreach (var sourceSubDir in Directory.GetDirectories(sourceDir))
            {
                string dirName = Path.GetFileName(sourceSubDir);
                string destSubDir = Path.Combine(destDir, dirName);
                CopyDirectoryWithLockedFiles(sourceSubDir, destSubDir, ref totalFiles, ref copiedFiles, ref skippedFiles, log);
            }
        }
    }
}