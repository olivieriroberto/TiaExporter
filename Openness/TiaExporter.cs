using Siemens.Engineering;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.ExternalSources;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using TiaOpennessExporterWinForms.Models;

namespace TiaOpennessExporterWinForms.Openness
{
    /// <summary>
    /// Esportatore TIA Portal: estrae blocchi, tag, TO e UDT in formato XML/SCL.
    /// Gestisce anche il pruning di file obsoleti per mantenere sync con il PLC.
    /// </summary>
    public static class TiaExporter
    {
        // =========================================================
        // MODELLI
        // =========================================================

        public class ExportOptionsModel
        {
            public bool ExportProjectFileCopy { get; set; } = false; // Sconsigliato: file binario pesante
            public bool ExportBlocksXml { get; set; } = true;
            public bool ExportPlcTagsXml { get; set; } = true;
            public bool ExportTechnologyObjectsXml { get; set; } = true;
            public bool ExportPlcTypesXml { get; set; } = true;
            public bool CreateSubfoldersByType { get; set; } = false;
            public bool OverwriteExisting { get; set; } = true;
            public bool PruneOrphanFiles { get; set; } = true;
            public bool PruneEmptyDirectories { get; set; } = true;
        }

        public class ExportProgress
        {
            public int Done { get; set; }
            public int Total { get; set; }
            public string Message { get; set; }
        }

        // =========================================================
        // EXPORT PRINCIPALE
        // =========================================================

        public static void ExportSelectedBlocks(
            string projectPath,
            string exportRootDir,
            PlcInfo plc,
            List<PlcBlockInfo> selectedBlocks,
            ExportOptionsModel options,
            Action<ExportProgress> onProgress,
            Func<bool> isCancellationRequested,
            List<TagTableInfo> selectedTags = null,          // ✅ NUOVO
            List<TechnologyObjectInfo> selectedTOs = null,   // ✅ NUOVO
            List<PlcTypeInfo> selectedUDTs = null)           // ✅ NUOVO
        {
            if (options == null) options = new ExportOptionsModel();
            if (onProgress == null) onProgress = _ => { };
            if (isCancellationRequested == null) isCancellationRequested = () => false;

            ValidateInputs(projectPath, exportRootDir, plc);
            Directory.CreateDirectory(exportRootDir);

            // Cartella dedicata per questo PLC
            string plcDirName = MakeSafeFolderName($"PLC_{plc.DeviceName}_{plc.CpuName}");
            string plcRoot = Path.Combine(exportRootDir, plcDirName);
            Directory.CreateDirectory(plcRoot);

            // Traccia tutti i file che creiamo (per il pruning)
            var expectedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Normalizza lista blocchi (rimuovi duplicati)
            var blocks = NormalizeBlocks(selectedBlocks);

            int totalSteps = CalculateTotalSteps(options, blocks.Count);
            int done = 0;

            void Report(string msg)
            {
                onProgress(new ExportProgress { Done = done, Total = totalSteps, Message = msg });
            }

            // ===== 1. COPIA PROGETTO (opzionale, sconsigliato) =====
            if (options.ExportProjectFileCopy)
            {
                if (isCancellationRequested())
                {
                    Report("CANCELLED: before project copy");
                    return;
                }

                try
                {
                    string dst = Path.Combine(plcRoot, Path.GetFileName(projectPath));
                    File.Copy(projectPath, dst, true);
                    expectedFiles.Add(Path.GetFullPath(dst));
                    done++;
                    Report($"OK: Project copy -> {dst}");
                }
                catch (Exception ex)
                {
                    done++;
                    Report($"ERROR: Project copy failed ({ex.Message})");
                }
            }

            // ===== CODICE CORRETTO per TiaExporter.cs =====

            if (!options.ExportBlocksXml && !options.ExportPlcTagsXml &&
                !options.ExportTechnologyObjectsXml && !options.ExportPlcTypesXml)
            {
                Report("WARNING: All export options are disabled");
                return;
            }

            // ===== 2. APERTURA PROGETTO TIA =====
            // 🧪 NUOVO: Prova a connettersi a TIA già aperto
            var (tia, project, wasAlreadyOpen, shouldDispose) =
                TryConnectToOpenTiaPortal(projectPath, Report);

            try
            {
                if (wasAlreadyOpen)
                {
                    Report("════════════════════════════════════════════════════════");
                    Report("🎉 SUCCESS! Exporting from TIA Portal already open!");
                    Report("⚡ You can continue working while export runs!");
                    Report("════════════════════════════════════════════════════════");
                }

                var plcSw = TiaProjectScanner.FindPlcSoftware(project, plc.UniqueKey);
                if (plcSw == null)
                    throw new InvalidOperationException($"PLC not found: {plc.UniqueKey}");

                var sourceSystemGroup = TryGetExternalSourceSystemGroup(plcSw);

                // ===== 3. EXPORT BLOCCHI =====
                if (options.ExportBlocksXml)
                {
                    ExportBlocks(plcSw, plcRoot, blocks, options, sourceSystemGroup, expectedFiles,
                                 ref done, Report, isCancellationRequested);
                }

                // ===== 4. EXPORT TAG TABLES =====
                if (options.ExportPlcTagsXml)
                {
                    ExportPlcTagTables(plcSw, plcRoot, expectedFiles, ref done, Report, isCancellationRequested, selectedTags);
                }

                // ===== 5. EXPORT TECHNOLOGY OBJECTS =====
                if (options.ExportTechnologyObjectsXml)
                {
                    ExportTechnologyObjects(plcSw, plcRoot, expectedFiles, ref done, Report, isCancellationRequested, selectedTOs);
                }

                // ===== 6. EXPORT PLC TYPES (UDT) =====
                if (options.ExportPlcTypesXml)
                {
                    ExportPlcTypes(plcSw, plcRoot, expectedFiles, ref done, Report, isCancellationRequested, selectedUDTs);
                }

                // ===== 7. PRUNING FILE OBSOLETI =====
                if (options.PruneOrphanFiles)
                {
                    PruneExportFolder(plcRoot, expectedFiles, options.PruneEmptyDirectories, Report);
                }

                Report("OK: Export completed successfully");
            }
            finally
            {
                try
                {
                    // IMPORTANTE: Chiudi progetto solo se non era già aperto
                    if (!wasAlreadyOpen)
                    {
                        Report("Closing project...");
                        project?.Close();
                    }
                    else
                    {
                        Report("Keeping project open (was already open)");
                    }
                }
                catch (Exception exClose)
                {
                    Report($"Warning while closing project: {exClose.Message}");
                }

                // Dispose TIA solo se dovremmo farlo
                if (shouldDispose && tia != null)
                {
                    try
                    {
                        tia.Dispose();
                    }
                    catch (Exception exDispose)
                    {
                        Report($"Warning while disposing TIA: {exDispose.Message}");
                    }
                }
            }
        }

        // =========================================================
        // EXPORT BLOCCHI
        // =========================================================

        private static void ExportBlocks(
            PlcSoftware plcSw,
            string plcRoot,
            List<PlcBlockInfo> blocks,
            ExportOptionsModel options,
            PlcExternalSourceSystemGroup sourceSystemGroup,
            HashSet<string> expectedFiles,
            ref int done,
            Action<string> report,
            Func<bool> isCancellationRequested)
        {
            foreach (var info in blocks)
            {
                if (isCancellationRequested())
                {
                    report("CANCELLED: Block export stopped");
                    return;
                }

                try
                {
                    var block = TiaProjectScanner.FindBlock(plcSw, info);
                    if (block == null)
                    {
                        done++;
                        report($"ERROR: Block not found {info.Type} {info.Name}");
                        continue;
                    }

                    string outDir = CalculateBlockOutputDir(plcRoot, info, options);
                    Directory.CreateDirectory(outDir);

                    string baseName = MakeSafeFileName($"{info.Type}_{info.Name}");

                    // Prova export SCL per FB/FC/OB
                    if (IsCodeBlockForScl(block) && sourceSystemGroup != null)
                    {
                        string sclFile = Path.Combine(outDir, baseName + ".scl");

                        try
                        {
                            TryDeleteFile(sclFile);
                            sourceSystemGroup.GenerateSource(
                                new[] { block },
                                new FileInfo(sclFile),
                                GenerateOptions.None);

                            expectedFiles.Add(Path.GetFullPath(sclFile));
                            done++;
                            report($"OK: Exported SCL {info.Type} {info.Name}");
                            continue;
                        }
                        catch
                        {
                            // Fallback a XML
                        }
                    }

                    // Export XML (tutti i tipi di blocco)
                    string xmlFile = Path.Combine(outDir, baseName + ".xml");

                    if (!options.OverwriteExisting && File.Exists(xmlFile))
                    {
                        expectedFiles.Add(Path.GetFullPath(xmlFile));
                        done++;
                        report($"OK: Skip existing {xmlFile}");
                        continue;
                    }

                    TryDeleteFile(xmlFile);
                    block.Export(new FileInfo(xmlFile), ExportOptions.WithDefaults);
                    expectedFiles.Add(Path.GetFullPath(xmlFile));

                    done++;
                    report($"OK: Exported XML {info.Type} {info.Name}");
                }
                catch (Exception ex)
                {
                    done++;
                    report($"ERROR: {info.Type} {info.Name} ({ex.Message})");
                }
            }
        }

        // =========================================================
        // EXPORT PLC TAG TABLES
        // =========================================================

        private static void ExportPlcTagTables(
            PlcSoftware plcSw,
            string plcRoot,
            HashSet<string> expectedFiles,
            ref int done,
            Action<string> report,
            Func<bool> isCancellationRequested,
            List<TagTableInfo> selectedTags = null)  // ✅ NUOVO
        {
            string tagsRootDir = Path.Combine(plcRoot, "PlcTags");
            Directory.CreateDirectory(tagsRootDir);

            var tagTableGroupProp = plcSw.GetType().GetProperty("TagTableGroup", BindingFlags.Instance | BindingFlags.Public);
            if (tagTableGroupProp == null)
            {
                report("INFO: TagTableGroup property not found");
                return;
            }

            var rootGroup = tagTableGroupProp.GetValue(plcSw);
            if (rootGroup == null)
            {
                report("INFO: TagTableGroup is null");
                return;
            }

            // ✅ Crea HashSet dei nomi selezionati per lookup veloce
            HashSet<string> selectedNames = null;
            if (selectedTags != null && selectedTags.Count > 0)
            {
                selectedNames = new HashSet<string>(selectedTags.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
                report($"INFO: Selective export - {selectedTags.Count} tag tables selected");
            }

            int exported = 0;
            ExportTagTableGroupRecursive(rootGroup, tagsRootDir, "", expectedFiles, ref exported, report, isCancellationRequested, selectedNames);

            done += exported;
            report($"OK: PLC Tags exported: {exported} tables");
        }

        private static void ExportTagTableGroupRecursive(
            object groupObj,
            string tagsRootDir,
            string relPath,
            HashSet<string> expectedFiles,
            ref int exported,
            Action<string> report,
            Func<bool> isCancellationRequested,
            HashSet<string> selectedNames = null)  // ✅ NUOVO
        {
            if (groupObj == null || isCancellationRequested()) return;

            // Export tag tables in questo gruppo
            var tagTablesProp = groupObj.GetType().GetProperty("TagTables", BindingFlags.Instance | BindingFlags.Public);
            var tagTablesObj = tagTablesProp?.GetValue(groupObj);

            if (tagTablesObj is System.Collections.IEnumerable tagTablesEnum)
            {
                foreach (var tt in tagTablesEnum)
                {
                    if (tt == null || isCancellationRequested()) continue;

                    string ttName = GetName(tt) ?? "TagTable";

                    // ✅ Skip se non è nella lista selezionata
                    if (selectedNames != null && !selectedNames.Contains(ttName))
                    {
                        continue;  // Skip questa tag table
                    }

                    string outDir = CalculateOutputDir(tagsRootDir, relPath);
                    Directory.CreateDirectory(outDir);

                    string fileBase = MakeSafeFileName($"TagTable_{ttName}");
                    string outFile = Path.Combine(outDir, fileBase + ".xml");

                    try
                    {
                        var exportMethod = tt.GetType().GetMethod("Export", new[] { typeof(FileInfo), typeof(ExportOptions) });
                        if (exportMethod == null)
                            throw new InvalidOperationException($"Export method not found on tag table '{ttName}'");

                        TryDeleteFile(outFile);
                        exportMethod.Invoke(tt, new object[] { new FileInfo(outFile), ExportOptions.WithDefaults });

                        expectedFiles.Add(Path.GetFullPath(outFile)); // ← FIX: Aggiungi a expectedFiles
                        exported++;
                        report($"OK: Exported TagTable '{ttName}'");
                    }
                    catch (Exception ex)
                    {
                        var real = (ex is TargetInvocationException && ex.InnerException != null) ? ex.InnerException : ex;
                        exported++;
                        report($"ERROR: TagTable '{ttName}' export failed ({real.Message})");
                    }
                }
            }

            // Ricorsione sui sottogruppi
            var groupsProp = groupObj.GetType().GetProperty("Groups", BindingFlags.Instance | BindingFlags.Public);
            var groupsObj = groupsProp?.GetValue(groupObj);

            if (groupsObj is System.Collections.IEnumerable groupsEnum)
            {
                foreach (var g in groupsEnum)
                {
                    if (g == null) continue;
                    string gName = GetName(g) ?? "Group";
                    string nextPath = string.IsNullOrWhiteSpace(relPath) ? gName : $"{relPath}/{gName}";
                    ExportTagTableGroupRecursive(g, tagsRootDir, nextPath, expectedFiles, ref exported, report, isCancellationRequested, selectedNames);  // ✅ Passa selectedNames
                }
            }
        }

        // =========================================================
        // EXPORT TECHNOLOGY OBJECTS
        // =========================================================

        private static void ExportTechnologyObjects(
            PlcSoftware plcSw,
            string plcRoot,
            HashSet<string> expectedFiles,
            ref int done,
            Action<string> report,
            Func<bool> isCancellationRequested,
            List<TechnologyObjectInfo> selectedTOs = null)  // ✅ NUOVO
        {
            string toRootDir = Path.Combine(plcRoot, "TechnologyObjects");
            Directory.CreateDirectory(toRootDir);

            string[] rootPropNames = { "TechnologicalObjectGroup", "TechnologyObjectGroup" };
            object rootGroup = null;

            foreach (var pn in rootPropNames)
            {
                var p = plcSw.GetType().GetProperty(pn, BindingFlags.Instance | BindingFlags.Public);
                if (p != null)
                {
                    try
                    {
                        var v = p.GetValue(plcSw);
                        if (v != null)
                        {
                            rootGroup = v;
                            break;
                        }
                    }
                    catch { }
                }
            }

            if (rootGroup == null)
            {
                report("INFO: No TechnologyObject root group found");
                return;
            }

            // ✅ Crea HashSet dei nomi selezionati
            HashSet<string> selectedNames = null;
            if (selectedTOs != null && selectedTOs.Count > 0)
            {
                selectedNames = new HashSet<string>(selectedTOs.Select(t => t.Name), StringComparer.OrdinalIgnoreCase);
                report($"INFO: Selective export - {selectedTOs.Count} technology objects selected");
            }

            int exported = 0;
            ExportToGroupRecursive(rootGroup, toRootDir, "", expectedFiles, ref exported, report, isCancellationRequested, selectedNames);

            done += exported;
            report($"OK: Technology Objects exported: {exported}");
        }

        private static void ExportToGroupRecursive(
            object groupObj,
            string toRootDir,
            string relPath,
            HashSet<string> expectedFiles,
            ref int exported,
            Action<string> report,
            Func<bool> isCancellationRequested,
            HashSet<string> selectedNames = null)  // ✅ NUOVO
        {
            if (groupObj == null || isCancellationRequested()) return;

            var toEnumerable = FindTechnologyObjectsEnumerable(groupObj);

            if (toEnumerable != null)
            {
                foreach (var to in toEnumerable)
                {
                    if (to == null || isCancellationRequested()) continue;

                    string toName = GetName(to) ?? "TechnologyObject";

                    // ✅ Skip se non è nella lista selezionata
                    if (selectedNames != null && !selectedNames.Contains(toName))
                    {
                        continue;  // Skip questo TO
                    }

                    string outDir = CalculateOutputDir(toRootDir, relPath);
                    Directory.CreateDirectory(outDir);

                    string baseName = MakeSafeFileName($"TO_{toName}");
                    string outFile = Path.Combine(outDir, baseName + ".xml");

                    try
                    {
                        TryDeleteFile(outFile);

                        var exportMethod = to.GetType().GetMethod("Export", new[] { typeof(FileInfo), typeof(ExportOptions) });
                        if (exportMethod != null)
                        {
                            exportMethod.Invoke(to, new object[] { new FileInfo(outFile), ExportOptions.WithDefaults });
                            expectedFiles.Add(Path.GetFullPath(outFile)); // ← FIX: Aggiungi a expectedFiles
                            exported++;
                            report($"OK: Exported TO '{toName}'");
                            continue;
                        }

                        exportMethod = to.GetType().GetMethod("Export", new[] { typeof(FileInfo) });
                        if (exportMethod != null)
                        {
                            exportMethod.Invoke(to, new object[] { new FileInfo(outFile) });
                            expectedFiles.Add(Path.GetFullPath(outFile)); // ← FIX: Aggiungi a expectedFiles
                            exported++;
                            report($"OK: Exported TO '{toName}'");
                            continue;
                        }

                        exported++;
                        report($"ERROR: TO '{toName}' has no Export method");
                    }
                    catch (Exception ex)
                    {
                        var real = (ex is TargetInvocationException && ex.InnerException != null) ? ex.InnerException : ex;
                        exported++;
                        report($"ERROR: TO '{toName}' export failed ({real.Message})");
                    }
                }
            }

            // Ricorsione sottogruppi
            var groupsProp = groupObj.GetType().GetProperty("Groups", BindingFlags.Instance | BindingFlags.Public);
            var groupsObj = groupsProp?.GetValue(groupObj);

            if (groupsObj is System.Collections.IEnumerable groupsEnum)
            {
                foreach (var child in groupsEnum)
                {
                    if (child == null) continue;
                    string childName = GetName(child) ?? "Group";
                    string nextPath = string.IsNullOrWhiteSpace(relPath) ? childName : $"{relPath}/{childName}";
                    ExportToGroupRecursive(child, toRootDir, nextPath, expectedFiles, ref exported, report, isCancellationRequested, selectedNames);  // ✅ Passa selectedNames
                }
            }
        }

        // =========================================================
        // EXPORT PLC TYPES (UDT)
        // =========================================================

        private static void ExportPlcTypes(
            PlcSoftware plcSw,
            string plcRoot,
            HashSet<string> expectedFiles,
            ref int done,
            Action<string> report,
            Func<bool> isCancellationRequested,
            List<PlcTypeInfo> selectedUDTs = null)  // ✅ NUOVO
        {
            string typesRootDir = Path.Combine(plcRoot, "PlcTypes");
            Directory.CreateDirectory(typesRootDir);

            var typeGroupProp = plcSw.GetType().GetProperty("TypeGroup", BindingFlags.Instance | BindingFlags.Public);
            if (typeGroupProp == null)
            {
                report("INFO: TypeGroup property not found");
                return;
            }

            var rootGroup = typeGroupProp.GetValue(plcSw);
            if (rootGroup == null)
            {
                report("INFO: TypeGroup is null");
                return;
            }

            // ✅ Crea HashSet dei nomi selezionati
            HashSet<string> selectedNames = null;
            if (selectedUDTs != null && selectedUDTs.Count > 0)
            {
                selectedNames = new HashSet<string>(selectedUDTs.Select(u => u.Name), StringComparer.OrdinalIgnoreCase);
                report($"INFO: Selective export - {selectedUDTs.Count} UDT types selected");
            }

            int exported = 0;
            ExportTypeGroupRecursive(rootGroup, typesRootDir, "", expectedFiles, ref exported, report, isCancellationRequested, selectedNames);

            done += exported;
            report($"OK: PLC Types exported: {exported}");
        }

        private static void ExportTypeGroupRecursive(
            object groupObj,
            string typesRootDir,
            string relPath,
            HashSet<string> expectedFiles,
            ref int exported,
            Action<string> report,
            Func<bool> isCancellationRequested,
            HashSet<string> selectedNames = null)  // ✅ NUOVO
        {
            if (groupObj == null || isCancellationRequested()) return;

            // Export types in questo gruppo
            var typesProp = groupObj.GetType().GetProperty("Types", BindingFlags.Instance | BindingFlags.Public);
            var typesObj = typesProp?.GetValue(groupObj);

            if (typesObj is System.Collections.IEnumerable typesEnum)
            {
                foreach (var t in typesEnum)
                {
                    if (t == null || isCancellationRequested()) continue;

                    string name = GetName(t) ?? "Type";

                    // ✅ Skip se non è nella lista selezionata
                    if (selectedNames != null && !selectedNames.Contains(name))
                    {
                        continue;  // Skip questo UDT
                    }

                    string outDir = CalculateOutputDir(typesRootDir, relPath);
                    Directory.CreateDirectory(outDir);

                    string baseName = MakeSafeFileName($"UDT_{name}");
                    string outFile = Path.Combine(outDir, baseName + ".xml");

                    try
                    {
                        TryDeleteFile(outFile);

                        var exportMethod = t.GetType().GetMethod("Export", new[] { typeof(FileInfo), typeof(ExportOptions) });
                        if (exportMethod == null)
                            throw new InvalidOperationException("Export method not found");

                        exportMethod.Invoke(t, new object[] { new FileInfo(outFile), ExportOptions.WithDefaults });

                        expectedFiles.Add(Path.GetFullPath(outFile)); // ← FIX: Aggiungi a expectedFiles
                        exported++;
                        report($"OK: Exported UDT '{name}'");
                    }
                    catch (Exception ex)
                    {
                        var real = (ex is TargetInvocationException && ex.InnerException != null) ? ex.InnerException : ex;
                        exported++;
                        report($"ERROR: UDT '{name}' export failed ({real.Message})");
                    }
                }
            }

            // Ricorsione sottogruppi
            var groupsProp = groupObj.GetType().GetProperty("Groups", BindingFlags.Instance | BindingFlags.Public);
            var groupsObj = groupsProp?.GetValue(groupObj);

            if (groupsObj is System.Collections.IEnumerable groupsEnum)
            {
                foreach (var g in groupsEnum)
                {
                    if (g == null) continue;
                    string gName = GetName(g) ?? "Group";
                    string nextPath = string.IsNullOrWhiteSpace(relPath) ? gName : $"{relPath}/{gName}";
                    ExportTypeGroupRecursive(g, typesRootDir, nextPath, expectedFiles, ref exported, report, isCancellationRequested, selectedNames);  // ✅ Passa selectedNames
                }
            }
        }

        // =========================================================
        // PRUNING (RIMOZIONE FILE OBSOLETI)
        // =========================================================

        private static void PruneExportFolder(
            string plcRoot,
            HashSet<string> expectedFiles,
            bool pruneEmptyDirs,
            Action<string> report)
        {
            var allowedExt = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                ".xml", ".scl", ".db", ".udt"
            };

            // Cancella file non attesi
            foreach (var file in Directory.EnumerateFiles(plcRoot, "*.*", SearchOption.AllDirectories))
            {
                var full = Path.GetFullPath(file);
                if (IsProtectedPath(full)) continue;

                var ext = Path.GetExtension(full);
                if (!allowedExt.Contains(ext)) continue;

                if (!expectedFiles.Contains(full))
                {
                    TryDeleteFile(full);
                    report($"OK: Pruned orphan file -> {Path.GetFileName(full)}");
                }
            }

            // Cancella cartelle vuote
            if (pruneEmptyDirs)
            {
                var dirs = Directory.EnumerateDirectories(plcRoot, "*", SearchOption.AllDirectories)
                    .OrderByDescending(d => d.Length)
                    .ToList();

                foreach (var dir in dirs)
                {
                    var fullDir = Path.GetFullPath(dir);
                    if (IsProtectedPath(fullDir)) continue;

                    if (Directory.Exists(fullDir) && !Directory.EnumerateFileSystemEntries(fullDir).Any())
                    {
                        try
                        {
                            Directory.Delete(fullDir, false);
                            report($"OK: Pruned empty dir -> {Path.GetFileName(fullDir)}");
                        }
                        catch { }
                    }
                }
            }
        }

        // =========================================================
        // HELPER FUNCTIONS
        // =========================================================

        private static void ValidateInputs(string projectPath, string exportRootDir, PlcInfo plc)
        {
            if (string.IsNullOrWhiteSpace(projectPath))
                throw new ArgumentException("projectPath is empty");
            if (!File.Exists(projectPath))
                throw new FileNotFoundException("Project file not found", projectPath);
            if (string.IsNullOrWhiteSpace(exportRootDir))
                throw new ArgumentException("exportRootDir is empty");
            if (plc == null)
                throw new ArgumentNullException(nameof(plc));
            if (string.IsNullOrWhiteSpace(plc.UniqueKey))
                throw new ArgumentException("plc.UniqueKey is empty");
        }

        private static List<PlcBlockInfo> NormalizeBlocks(List<PlcBlockInfo> blocks)
        {
            return (blocks ?? new List<PlcBlockInfo>())
                .Where(b => b != null && !string.IsNullOrWhiteSpace(b.Name))
                .GroupBy(b => $"{b.Path}|{b.Type}|{b.Name}", StringComparer.Ordinal)
                .Select(g => g.First())
                .ToList();
        }

        private static int CalculateTotalSteps(ExportOptionsModel options, int blockCount)
        {
            int total = 0;
            if (options.ExportProjectFileCopy) total++;
            if (options.ExportBlocksXml) total += blockCount;
            return total;
        }

        private static string CalculateBlockOutputDir(string plcRoot, PlcBlockInfo info, ExportOptionsModel options)
        {
            string outDir = Path.Combine(plcRoot, "ProgramBlocks");

            if (options.CreateSubfoldersByType && !string.IsNullOrWhiteSpace(info.Type))
                outDir = Path.Combine(outDir, info.Type);

            if (!string.IsNullOrWhiteSpace(info.Path))
            {
                foreach (var p in info.Path.Split('/'))
                    outDir = Path.Combine(outDir, MakeSafeFolderName(p));
            }

            return outDir;
        }

        private static string CalculateOutputDir(string rootDir, string relPath)
        {
            if (string.IsNullOrWhiteSpace(relPath)) return rootDir;

            string outDir = rootDir;
            foreach (var p in relPath.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries))
                outDir = Path.Combine(outDir, MakeSafeFolderName(p));

            return outDir;
        }

        private static PlcExternalSourceSystemGroup TryGetExternalSourceSystemGroup(PlcSoftware plcSw)
        {
            if (plcSw == null) return null;

            var prop = plcSw.GetType()
                .GetProperties(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(p => typeof(PlcExternalSourceSystemGroup).IsAssignableFrom(p.PropertyType));

            return prop?.GetValue(plcSw) as PlcExternalSourceSystemGroup;
        }

        private static System.Collections.IEnumerable FindTechnologyObjectsEnumerable(object groupObj)
        {
            if (groupObj == null) return null;

            string[] preferredNames = { "TechnologyObjects", "TechnologicalObjects", "Objects", "Items" };

            foreach (var name in preferredNames)
            {
                var p = groupObj.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.Public);
                if (p == null || p.GetIndexParameters().Length > 0) continue;

                object v = null;
                try { v = p.GetValue(groupObj); } catch { }

                if (v is System.Collections.IEnumerable en)
                    return en;
            }

            return null;
        }

        private static bool IsCodeBlockForScl(object block)
        {
            return IsPlcBlockType(block, "PlcFunctionBlock") ||
                   IsPlcBlockType(block, "PlcFunction") ||
                   IsPlcBlockType(block, "PlcOrganizationBlock");
        }

        private static bool IsPlcBlockType(object block, string typeNameEndsWith)
        {
            if (block == null) return false;
            var tn = block.GetType().Name ?? "";
            return tn.Equals(typeNameEndsWith, StringComparison.Ordinal) ||
                   tn.EndsWith(typeNameEndsWith, StringComparison.Ordinal);
        }

        private static string GetName(object obj)
        {
            if (obj == null) return null;
            var p = obj.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
            return p?.GetValue(obj) as string;
        }

        private static string MakeSafeFileName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            return name;
        }

        private static string MakeSafeFolderName(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars())
                name = name.Replace(c, '_');
            name = name.Trim();
            return string.IsNullOrWhiteSpace(name) ? "_" : name;
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (!File.Exists(path)) return;
                try { File.SetAttributes(path, FileAttributes.Normal); } catch { }
                File.Delete(path);
            }
            catch { }
        }

        private static bool IsProtectedPath(string fullPath)
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return true;

            if (fullPath.IndexOf(Path.DirectorySeparatorChar + ".git" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;

            var name = Path.GetFileName(fullPath);
            if (string.Equals(name, ".gitignore", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(name, ".gitattributes", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(name, "README.md", StringComparison.OrdinalIgnoreCase)) return true;

            return false;
        }

        // ============================================================
        // NUOVO METODO: Aggiungi ALLA FINE della classe TiaExporter
        // (Stesso metodo di TiaProjectScanner)
        // ============================================================

        /// <summary>
        /// Prova a connettersi a TIA Portal già aperto.
        /// Se non trova TIA aperto o il progetto non è aperto, apre una nuova istanza.
        /// </summary>
        private static (TiaPortal tia, Project project, bool wasAlreadyOpen, bool shouldDispose)
            TryConnectToOpenTiaPortal(string projectPath, Action<string> log)
        {
            log?.Invoke("🔍 Checking for running TIA Portal instances...");

            try
            {
                var processes = TiaPortal.GetProcesses();

                if (processes != null && processes.Count > 0)
                {
                    log?.Invoke($"✓ Found {processes.Count} TIA Portal instance(s) running");

                    foreach (var process in processes)
                    {
                        try
                        {
                            log?.Invoke($"  → Attempting to attach to TIA Portal (PID: {process.Id})...");

                            var tia = process.Attach();
                            log?.Invoke("  ✓ Successfully attached");

                            string targetPath = new FileInfo(projectPath).FullName;
                            log?.Invoke($"  → Looking for project: {Path.GetFileName(targetPath)}");

                            foreach (var openProject in tia.Projects)
                            {
                                try
                                {
                                    string openPath = openProject.Path?.FullName;

                                    if (!string.IsNullOrEmpty(openPath))
                                    {
                                        log?.Invoke($"    → Found: {Path.GetFileName(openPath)}");

                                        if (string.Equals(openPath, targetPath, StringComparison.OrdinalIgnoreCase))
                                        {
                                            log?.Invoke("🎉 MATCH! Using already open project!");
                                            return (tia, openProject, true, false);
                                        }
                                    }
                                }
                                catch (Exception ex)
                                {
                                    log?.Invoke($"    ⚠️ Error reading project: {ex.Message}");
                                }
                            }

                            log?.Invoke("  → Project not open, trying to open it...");

                            try
                            {
                                var project = tia.Projects.Open(new FileInfo(projectPath));
                                log?.Invoke("  ✓ Opened in existing TIA instance");
                                return (tia, project, false, false);
                            }
                            catch (Exception openEx)
                            {
                                log?.Invoke($"  ✗ Cannot open: {openEx.Message}");
                                continue;
                            }
                        }
                        catch (Exception attachEx)
                        {
                            log?.Invoke($"  ✗ Attach failed: {attachEx.Message}");
                            continue;
                        }
                    }

                    log?.Invoke("⚠️ Could not use running TIA Portal");
                }
                else
                {
                    log?.Invoke("ℹ️ No running TIA Portal found");
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"⚠️ GetProcesses error: {ex.Message}");

                if (ex is System.MissingMethodException ||
                    ex is System.NotSupportedException ||
                    ex.Message.Contains("not found") ||
                    ex.Message.Contains("not supported"))
                {
                    log?.Invoke("════════════════════════════════════════════════════════");
                    log?.Invoke("❌ GetProcesses() API NOT AVAILABLE in your TIA version");
                    log?.Invoke("   Close TIA Portal before exporting.");
                    log?.Invoke("════════════════════════════════════════════════════════");
                }
            }

            // Fallback: nuova istanza
            log?.Invoke("📂 Starting new TIA Portal instance...");

            try
            {
                var newTia = new TiaPortal(TiaPortalMode.WithoutUserInterface);
                log?.Invoke($"📂 Opening: {Path.GetFileName(projectPath)}");
                var newProject = newTia.Projects.Open(new FileInfo(projectPath));
                log?.Invoke("✓ Opened successfully");

                return (newTia, newProject, false, true);
            }
            catch (Exception openEx)
            {
                log?.Invoke($"❌ Cannot open project: {openEx.Message}");

                if (openEx.Message.Contains("già aperto") || openEx.Message.Contains("already"))
                {
                    log?.Invoke("════════════════════════════════════════════════════════");
                    log?.Invoke("❌ Project LOCKED - Close TIA Portal and retry");
                    log?.Invoke("════════════════════════════════════════════════════════");
                }

                throw;
            }
        }
        /// <summary>
        /// Export Hardware Configuration to YAML
        /// </summary>
        public static void ExportHardwareConfigurationPublic(
            object project,
            string exportRootDir,
            HashSet<string> expectedFiles,
            ref int done,
            Action<string> report,
            Func<bool> isCancellationRequested)
        {
            try
            {
                string hwDir = Path.Combine(exportRootDir, "Hardware");
                Directory.CreateDirectory(hwDir);

                var sb = new StringBuilder();
                sb.AppendLine("# Hardware Configuration");
                sb.AppendLine();
                sb.AppendLine("Devices:");

                // Accedi ai devices
                var devicesProp = project.GetType().GetProperty("Devices", BindingFlags.Instance | BindingFlags.Public);
                if (devicesProp != null)
                {
                    var devices = devicesProp.GetValue(project);
                    if (devices is System.Collections.IEnumerable devicesEnum)
                    {
                        int deviceCount = 0;

                        foreach (var device in devicesEnum)
                        {
                            if (device == null || isCancellationRequested()) continue;

                            try
                            {
                                string deviceName = GetName(device) ?? "Unknown";
                                sb.AppendLine($"  - Name: {deviceName}");

                                // DeviceItems - solo primo livello
                                var itemsProp = device.GetType().GetProperty("DeviceItems", BindingFlags.Instance | BindingFlags.Public);
                                if (itemsProp != null)
                                {
                                    var items = itemsProp.GetValue(device);
                                    if (items is System.Collections.IEnumerable itemsEnum)
                                    {
                                        sb.AppendLine("    Modules:");

                                        foreach (var item in itemsEnum)
                                        {
                                            if (item == null) continue;

                                            string itemName = GetName(item) ?? "Module";
                                            int slot = -1;
                                            string orderNumber = "";
                                            bool isPlugged = false;

                                            // Estrai proprietà base
                                            var props = item.GetType().GetProperties(BindingFlags.Instance | BindingFlags.Public);
                                            foreach (var prop in props)
                                            {
                                                try
                                                {
                                                    if (prop.Name == "PositionNumber")
                                                    {
                                                        var val = prop.GetValue(item);
                                                        if (val is int intVal) slot = intVal;
                                                    }
                                                    else if (prop.Name == "TypeIdentifier")
                                                    {
                                                        string typeId = prop.GetValue(item)?.ToString() ?? "";
                                                        if (typeId.Contains("OrderNumber:"))
                                                            orderNumber = typeId.Split(':')[1].Split('/')[0].Trim();
                                                    }
                                                    else if (prop.Name == "IsPlugged")
                                                    {
                                                        var val = prop.GetValue(item);
                                                        if (val is bool boolVal) isPlugged = boolVal;
                                                    }
                                                }
                                                catch { }
                                            }

                                            sb.AppendLine($"      - Slot: {slot}");
                                            sb.AppendLine($"        Name: {itemName}");
                                            if (!string.IsNullOrEmpty(orderNumber))
                                                sb.AppendLine($"        OrderNumber: {orderNumber}");
                                            sb.AppendLine($"        IsPlugged: {isPlugged}");
                                        }
                                    }
                                }

                                sb.AppendLine();
                                deviceCount++;
                            }
                            catch (Exception ex)
                            {
                                report($"WARN: Error processing device: {ex.Message}");
                            }
                        }

                        if (deviceCount > 0)
                        {
                            string yamlFile = Path.Combine(hwDir, "hardware_config.yaml");
                            File.WriteAllText(yamlFile, sb.ToString(), Encoding.UTF8);
                            expectedFiles.Add(Path.GetFullPath(yamlFile));
                            done++;
                            report($"OK: Hardware configuration exported ({deviceCount} devices)");
                            return;
                        }
                    }
                }

                report("INFO: No devices found");
            }
            catch (Exception ex)
            {
                report($"ERROR: Hardware export failed - {ex.Message}");
            }
        }


    }
}