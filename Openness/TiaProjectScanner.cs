using Siemens.Engineering;
using Siemens.Engineering.HW;
using Siemens.Engineering.HW.Features;
using Siemens.Engineering.SW;
using Siemens.Engineering.SW.Blocks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using TiaOpennessExporterWinForms.Models;

namespace TiaOpennessExporterWinForms.Openness
{
    /// <summary>
    /// Scansiona progetti TIA Portal per estrarre informazioni su PLC, blocchi, tag, TO e UDT.
    /// Thread-safe: usa SemaphoreSlim per serializzare accessi concorrenti.
    /// </summary>
    public static class TiaProjectScanner
    {
        private static SemaphoreSlim s_scanLock = new SemaphoreSlim(1, 1);

        /// <summary>
        /// Scansiona un progetto TIA e restituisce la lista di tutti i PLC trovati.
        /// </summary>
        public static List<PlcInfo> ScanPlcs(string projectPath, Action<string> log = null)
        {
            if (string.IsNullOrWhiteSpace(projectPath))
                throw new ArgumentException("Project path is empty.");

            if (!File.Exists(projectPath) && !Directory.Exists(projectPath))
                throw new FileNotFoundException("Project file not found.", projectPath);

            var result = new List<PlcInfo>();

            s_scanLock.Wait();
            try
            {
                // 🧪 NUOVO: Prova a connettersi a TIA già aperto
                var (tia, project, wasAlreadyOpen, shouldDispose) =
                    TryConnectToOpenTiaPortal(projectPath, log);

                try
                {
                    if (wasAlreadyOpen)
                    {
                        log?.Invoke("════════════════════════════════════════════════════════");
                        log?.Invoke("🎉 SUCCESS! Working with TIA Portal already open!");
                        log?.Invoke("⚡ You can continue working in TIA Portal while scanning");
                        log?.Invoke("════════════════════════════════════════════════════════");
                    }

                    foreach (var device in EnumerateAllDevices(project))
                    {
                        log?.Invoke($"Device: {device.Name}");

                        foreach (var rootItem in device.DeviceItems)
                        {
                            foreach (var item in EnumerateDeviceItemsRecursive(rootItem))
                            {
                                var swContainer = item.GetService<SoftwareContainer>();
                                if (swContainer?.Software == null)
                                    continue;

                                if (swContainer.Software is PlcSoftware plc)
                                {
                                    var plcInfo = new PlcInfo
                                    {
                                        DeviceName = device.Name ?? "(device)",
                                        DeviceItemName = item.Name ?? "(item)",
                                        CpuName = plc.Name ?? "PLC"
                                    };

                                    plcInfo.UniqueKey = $"{plcInfo.DeviceName}|{plcInfo.DeviceItemName}|{plcInfo.CpuName}";

                                    if (result.Exists(p => string.Equals(p.UniqueKey, plcInfo.UniqueKey, StringComparison.Ordinal)))
                                        continue;

                                    log?.Invoke($"  >>> FOUND PLC: {plcInfo.DeviceName} / {plcInfo.CpuName}");

                                    // Scan blocchi
                                    if (plc.BlockGroup != null)
                                        EnumerateBlocks(plc.BlockGroup, "", plcInfo.Blocks);

                                    // Scan tag tables
                                    plcInfo.TagTables = ScanPlcTagTables(plc, log);

                                    // Scan technology objects
                                    plcInfo.TechnologyObjects = ScanTechnologyObjects(plc, log);

                                    // Scan PLC types (UDT)
                                    plcInfo.PlcTypes = ScanPlcTypes(plc, log);

                                    result.Add(plcInfo);
                                }
                            }
                        }
                    }
                }
                finally
                {
                    try
                    {
                        // IMPORTANTE: Chiudi progetto solo se non era già aperto
                        if (!wasAlreadyOpen)
                        {
                            log?.Invoke("Closing project...");
                            project?.Close();
                        }
                        else
                        {
                            log?.Invoke("Keeping project open (was already open)");
                        }
                    }
                    catch (Exception exClose)
                    {
                        log?.Invoke($"Warning while closing project: {exClose.Message}");
                    }

                    // Dispose TIA solo se dovremmo farlo
                    if (shouldDispose)
                    {
                        try
                        {
                            tia?.Dispose();
                        }
                        catch (Exception exDispose)
                        {
                            log?.Invoke($"Warning while disposing TIA: {exDispose.Message}");
                        }
                    }
                }
            }
            finally
            {
                s_scanLock.Release();
            }

            log?.Invoke($"Scan completed. PLCs found: {result.Count}");
            return result;
        }

        /// <summary>
        /// Trova un PlcSoftware in un progetto già aperto tramite UniqueKey
        /// </summary>
        public static PlcSoftware FindPlcSoftware(Project project, string uniqueKey)
        {
            if (project == null) throw new ArgumentNullException(nameof(project));
            if (string.IsNullOrWhiteSpace(uniqueKey)) throw new ArgumentException("UniqueKey is empty", nameof(uniqueKey));

            foreach (var device in EnumerateAllDevices(project))
            {
                foreach (var rootItem in device.DeviceItems)
                {
                    foreach (var item in EnumerateDeviceItemsRecursive(rootItem))
                    {
                        var swContainer = item.GetService<SoftwareContainer>();
                        if (swContainer?.Software is PlcSoftware plc)
                        {
                            string key = $"{device.Name}|{item.Name}|{plc.Name}";
                            if (string.Equals(key, uniqueKey, StringComparison.Ordinal))
                                return plc;
                        }
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Trova un blocco specifico nel PlcSoftware
        /// </summary>
        public static PlcBlock FindBlock(PlcSoftware plc, PlcBlockInfo info)
        {
            if (plc == null) throw new ArgumentNullException(nameof(plc));
            if (info == null) throw new ArgumentNullException(nameof(info));

            var rootGroup = plc.BlockGroup;
            if (rootGroup == null) return null;

            var group = ResolveGroupByPath(rootGroup, info.Path);
            if (group == null) return null;

            foreach (var b in group.Blocks)
            {
                if (string.Equals(b.Name, info.Name, StringComparison.Ordinal))
                    return b;
            }

            return null;
        }

        // =========================================================
        // ENUMERAZIONE DEVICES
        // =========================================================

        private static IEnumerable<Device> EnumerateAllDevices(Project project)
        {
            foreach (var d in project.Devices)
                yield return d;

            foreach (var g in project.DeviceGroups)
            {
                foreach (var d in EnumerateDevicesFromGroup(g))
                    yield return d;
            }
        }

        private static IEnumerable<Device> EnumerateDevicesFromGroup(DeviceUserGroup group)
        {
            foreach (var d in group.Devices)
                yield return d;

            foreach (var sub in group.Groups)
            {
                foreach (var d in EnumerateDevicesFromGroup(sub))
                    yield return d;
            }
        }

        private static IEnumerable<DeviceItem> EnumerateDeviceItemsRecursive(DeviceItem root)
        {
            yield return root;

            foreach (DeviceItem child in root.DeviceItems)
            {
                foreach (var x in EnumerateDeviceItemsRecursive(child))
                    yield return x;
            }
        }

        // =========================================================
        // SCAN BLOCCHI
        // =========================================================

        private static void EnumerateBlocks(PlcBlockGroup group, string path, List<PlcBlockInfo> acc)
        {
            foreach (var b in group.Blocks)
            {
                acc.Add(new PlcBlockInfo
                {
                    Name = b.Name,
                    Type = NormalizeBlockType(b),
                    Path = path
                });
            }

            foreach (var g in group.Groups)
            {
                var childPath = string.IsNullOrEmpty(path) ? g.Name : path + "/" + g.Name;
                EnumerateBlocks(g, childPath, acc);
            }
        }

        private static string NormalizeBlockType(PlcBlock block)
        {
            if (block == null) return "BLOCK";

            string tn = (block.GetType().Name ?? "").ToUpperInvariant();

            if (tn.Contains("ORGANIZATIONBLOCK")) return "OB";
            if (tn.Contains("FUNCTIONBLOCK")) return "FB";
            if (tn.Equals("PLCFUNCTION") || tn.Contains("PLCFUNCTION")) return "FC";
            if (tn.Contains("DATABLOCK")) return "DB";
            if (tn.Contains("STRUCTTYPE") || tn.Contains("UDT") || tn.Contains("TYPE")) return "UDT";

            return tn;
        }

        private static PlcBlockGroup ResolveGroupByPath(PlcBlockGroup root, string path)
        {
            if (root == null) return null;
            if (string.IsNullOrWhiteSpace(path)) return root;

            var parts = path.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            PlcBlockGroup current = root;

            foreach (var p in parts)
            {
                PlcBlockGroup next = null;
                foreach (var g in current.Groups)
                {
                    if (string.Equals(g.Name, p, StringComparison.Ordinal))
                    {
                        next = g;
                        break;
                    }
                }
                if (next == null) return null;
                current = next;
            }

            return current;
        }

        // =========================================================
        // SCAN TAG TABLES
        // =========================================================

        private static List<TagTableInfo> ScanPlcTagTables(PlcSoftware plcSw, Action<string> log = null)
        {
            var list = new List<TagTableInfo>();
            if (plcSw == null) return list;

            var tagTableGroupProp = plcSw.GetType().GetProperty("TagTableGroup", BindingFlags.Instance | BindingFlags.Public);
            var rootGroup = tagTableGroupProp?.GetValue(plcSw);
            if (rootGroup == null)
            {
                log?.Invoke("INFO: TagTableGroup not found or null");
                return list;
            }

            void Recurse(object groupObj, string path)
            {
                var tagTablesProp = groupObj.GetType().GetProperty("TagTables", BindingFlags.Instance | BindingFlags.Public);
                var tagTablesObj = tagTablesProp?.GetValue(groupObj);

                if (tagTablesObj is System.Collections.IEnumerable en)
                {
                    foreach (var tt in en)
                    {
                        if (tt == null) continue;
                        var name = GetName(tt);
                        if (!string.IsNullOrWhiteSpace(name))
                            list.Add(new TagTableInfo { Name = name, Path = path ?? "" });
                    }
                }

                var groupsProp = groupObj.GetType().GetProperty("Groups", BindingFlags.Instance | BindingFlags.Public);
                var groupsObj = groupsProp?.GetValue(groupObj);

                if (groupsObj is System.Collections.IEnumerable gen)
                {
                    foreach (var g in gen)
                    {
                        if (g == null) continue;
                        var gName = GetName(g) ?? "Group";
                        var nextPath = string.IsNullOrWhiteSpace(path) ? gName : (path + "/" + gName);
                        Recurse(g, nextPath);
                    }
                }
            }

            Recurse(rootGroup, "");
            log?.Invoke($"TagTables found: {list.Count}");
            return list;
        }

        // =========================================================
        // SCAN TECHNOLOGY OBJECTS
        // =========================================================

        private static List<TechnologyObjectInfo> ScanTechnologyObjects(PlcSoftware plcSw, Action<string> log = null)
        {
            var list = new List<TechnologyObjectInfo>();
            if (plcSw == null) return list;

            // Prova prima proprietà diretta
            if (TryReadTechnologyObjectsFromEnumerableProperty(plcSw, "TechnologyObjects", list))
            {
                log?.Invoke($"TechnologyObjects found: {list.Count}");
                return list;
            }

            // Prova gruppi root
            string[] groupPropNames = new[]
            {
                "TechnologicalObjectGroup",
                "TechnologyObjectGroup",
                "TechnologyObjectsGroup"
            };

            // 🔧 FIX: Scansiona TUTTI i gruppi, non uscire al primo match
            string usedPropName = null;
            foreach (var propName in groupPropNames)
            {
                var prop = plcSw.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                var rootGroup = prop?.GetValue(plcSw);
                if (rootGroup == null) continue;

                if (usedPropName == null)
                    usedPropName = propName;

                RecurseTechGroup(rootGroup);
                // 🔧 FIX: NON fare return qui, continua a cercare in tutti i gruppi possibili
            }

            log?.Invoke($"TechnologyObjects found{(usedPropName != null ? $" ({usedPropName})" : "")}: {list.Count}");
            return list;

            void RecurseTechGroup(object groupObj)
            {
                if (groupObj == null) return;

                // 🔧 FIX: Prova TUTTI i possibili nomi di proprietà (come fa l'exporter)
                string[] toPropertyNames = { "TechnologyObjects", "TechnologicalObjects", "Objects", "Items" };

                foreach (var propName in toPropertyNames)
                {
                    var toProp = groupObj.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
                    if (toProp == null || toProp.GetIndexParameters().Length > 0) continue;

                    object toObj = null;
                    try { toObj = toProp.GetValue(groupObj); } catch { continue; }

                    if (toObj is System.Collections.IEnumerable toEnum)
                    {
                        foreach (var to in toEnum)
                        {
                            if (to == null) continue;
                            var name = GetName(to);
                            if (!string.IsNullOrWhiteSpace(name))
                                list.Add(new TechnologyObjectInfo { Name = name });
                        }
                        break; // Trovato, non cercare altri nomi di proprietà
                    }
                }

                // Ricorsione sui sottogruppi
                var groupsProp = groupObj.GetType().GetProperty("Groups", BindingFlags.Instance | BindingFlags.Public);
                var groupsObj = groupsProp?.GetValue(groupObj);

                if (groupsObj is System.Collections.IEnumerable gEnum)
                {
                    foreach (var g in gEnum)
                    {
                        if (g == null) continue;
                        RecurseTechGroup(g);
                    }
                }
            }
        }

        private static bool TryReadTechnologyObjectsFromEnumerableProperty(
            object obj,
            string propName,
            List<TechnologyObjectInfo> list)
        {
            var prop = obj.GetType().GetProperty(propName, BindingFlags.Instance | BindingFlags.Public);
            var v = prop?.GetValue(obj);
            var en = v as System.Collections.IEnumerable;
            if (en == null) return false;

            foreach (var item in en)
            {
                if (item == null) continue;
                var name = GetName(item);
                if (!string.IsNullOrWhiteSpace(name))
                    list.Add(new TechnologyObjectInfo { Name = name });
            }

            return list.Count > 0;
        }

        // =========================================================
        // SCAN PLC TYPES (UDT)
        // =========================================================

        private static List<PlcTypeInfo> ScanPlcTypes(PlcSoftware plcSw, Action<string> log = null)
        {
            var list = new List<PlcTypeInfo>();
            if (plcSw == null) return list;

            var typeGroupProp = plcSw.GetType().GetProperty("TypeGroup", BindingFlags.Instance | BindingFlags.Public);
            var rootGroup = typeGroupProp?.GetValue(plcSw);
            if (rootGroup == null)
            {
                log?.Invoke("INFO: TypeGroup not found or null");
                return list;
            }

            void Recurse(object groupObj, string path)
            {
                if (groupObj == null) return;

                var typesProp = groupObj.GetType().GetProperty("Types", BindingFlags.Instance | BindingFlags.Public);
                var typesObj = typesProp?.GetValue(groupObj);
                var en = typesObj as System.Collections.IEnumerable;
                if (en != null)
                {
                    foreach (var t in en)
                    {
                        if (t == null) continue;
                        var name = GetName(t);
                        if (!string.IsNullOrWhiteSpace(name))
                            list.Add(new PlcTypeInfo { Name = name, Path = path ?? "" });
                    }
                }

                var groupsProp = groupObj.GetType().GetProperty("Groups", BindingFlags.Instance | BindingFlags.Public);
                var groupsObj = groupsProp?.GetValue(groupObj);
                var gen = groupsObj as System.Collections.IEnumerable;
                if (gen != null)
                {
                    foreach (var g in gen)
                    {
                        if (g == null) continue;
                        var gName = GetName(g) ?? "Group";
                        var nextPath = string.IsNullOrWhiteSpace(path) ? gName : (path + "/" + gName);
                        Recurse(g, nextPath);
                    }
                }
            }

            Recurse(rootGroup, "");
            log?.Invoke($"PlcTypes found: {list.Count}");
            return list;
        }

        // =========================================================
        // HELPER
        // =========================================================

        private static string GetName(object obj)
        {
            if (obj == null) return null;
            var p = obj.GetType().GetProperty("Name", BindingFlags.Instance | BindingFlags.Public);
            return p?.GetValue(obj) as string;
        }

        // ============================================================
        // NUOVO METODO: Aggiungi ALLA FINE della classe TiaProjectScanner
        // (Prima della chiusura della classe)
        // ============================================================

        /// <summary>
        /// Prova a connettersi a TIA Portal già aperto.
        /// Se non trova TIA aperto o il progetto non è aperto, apre una nuova istanza.
        /// </summary>
        /// <returns>(TiaPortal instance, Project, wasAlreadyOpen, shouldDispose)</returns>
        private static (TiaPortal tia, Project project, bool wasAlreadyOpen, bool shouldDispose)
            TryConnectToOpenTiaPortal(string projectPath, Action<string> log)
        {
            log?.Invoke("🔍 Checking for running TIA Portal instances...");

            try
            {
                // STEP 1: Prova a ottenere processi TIA in esecuzione
                var processes = TiaPortal.GetProcesses();

                if (processes != null && processes.Count > 0)
                {
                    log?.Invoke($"✓ Found {processes.Count} TIA Portal instance(s) running");

                    foreach (var process in processes)
                    {
                        try
                        {
                            log?.Invoke($"  → Attempting to attach to TIA Portal (PID: {process.Id})...");

                            // STEP 2: Connettiti all'istanza in esecuzione
                            var tia = process.Attach();
                            log?.Invoke("  ✓ Successfully attached to TIA Portal process");

                            // STEP 3: Cerca il progetto già aperto
                            string targetPath = new FileInfo(projectPath).FullName;
                            log?.Invoke($"  → Looking for project: {Path.GetFileName(targetPath)}");

                            foreach (var openProject in tia.Projects)
                            {
                                try
                                {
                                    string openPath = openProject.Path?.FullName;

                                    if (!string.IsNullOrEmpty(openPath))
                                    {
                                        log?.Invoke($"    → Found open project: {Path.GetFileName(openPath)}");

                                        if (string.Equals(openPath, targetPath, StringComparison.OrdinalIgnoreCase))
                                        {
                                            log?.Invoke("🎉 MATCH! This is our project!");
                                            return (tia, openProject, true, false);
                                        }
                                    }
                                }
                                catch (Exception ex)
                                {
                                    log?.Invoke($"    ⚠️ Could not read project info: {ex.Message}");
                                }
                            }

                            log?.Invoke("  → TIA Portal is running but our project is not open in it");

                            // TIA è aperto ma non ha questo progetto
                            // Prova ad aprire il progetto nell'istanza esistente
                            try
                            {
                                log?.Invoke("  → Attempting to open project in existing TIA Portal...");
                                var project = tia.Projects.Open(new FileInfo(projectPath));
                                log?.Invoke("  ✓ Opened project in existing TIA Portal instance");
                                return (tia, project, false, false);
                            }
                            catch (Exception openEx)
                            {
                                log?.Invoke($"  ✗ Cannot open project in this instance: {openEx.Message}");
                                continue;
                            }
                        }
                        catch (Exception attachEx)
                        {
                            log?.Invoke($"  ✗ Failed to attach: {attachEx.Message}");
                            continue;
                        }
                    }

                    log?.Invoke("⚠️ Could not use any running TIA Portal instance");
                }
                else
                {
                    log?.Invoke("ℹ️ No running TIA Portal instances found");
                }
            }
            catch (Exception ex)
            {
                log?.Invoke($"⚠️ Error checking for TIA processes: {ex.Message}");
                log?.Invoke($"⚠️ Exception type: {ex.GetType().Name}");

                // Se GetProcesses() non esiste, lo vedremo qui
                if (ex is System.MissingMethodException ||
                    ex is System.NotSupportedException ||
                    ex.Message.Contains("not found") ||
                    ex.Message.Contains("does not contain") ||
                    ex.Message.Contains("not supported"))
                {
                    log?.Invoke("════════════════════════════════════════════════════════");
                    log?.Invoke("❌ TEST RESULT: GetProcesses() API NOT AVAILABLE");
                    log?.Invoke("   Your TIA Portal version does not support this feature.");
                    log?.Invoke("   You must close TIA Portal before scanning/exporting.");
                    log?.Invoke("════════════════════════════════════════════════════════");
                }
            }

            // Fallback: apri nuova istanza (comportamento originale)
            log?.Invoke("📂 Starting new TIA Portal instance (UI closed)...");

            try
            {
                var newTia = new TiaPortal(TiaPortalMode.WithoutUserInterface);
                log?.Invoke($"📂 Opening project: {Path.GetFileName(projectPath)}");
                var newProject = newTia.Projects.Open(new FileInfo(projectPath));
                log?.Invoke("✓ Project opened successfully");

                return (newTia, newProject, false, true);
            }
            catch (Exception openEx)
            {
                log?.Invoke($"❌ ERROR: Cannot open project: {openEx.Message}");

                if (openEx.Message.Contains("già aperto") || openEx.Message.Contains("already"))
                {
                    log?.Invoke("════════════════════════════════════════════════════════");
                    log?.Invoke("❌ Project is LOCKED by another TIA Portal instance");
                    log?.Invoke("   SOLUTION: Close TIA Portal completely and try again");
                    log?.Invoke("════════════════════════════════════════════════════════");
                }

                throw;
            }
        }
    }
}