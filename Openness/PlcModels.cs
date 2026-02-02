using System;
using System.Collections.Generic;

namespace TiaOpennessExporterWinForms.Models
{
    /// <summary>
    /// Rappresenta un PLC trovato nel progetto TIA Portal.
    /// Contiene tutti i blocchi, tag, TO e UDT.
    /// </summary>
    public sealed class PlcInfo
    {
        public string DeviceName { get; set; }
        public string DeviceItemName { get; set; }
        public string CpuName { get; set; }

        /// <summary>
        /// Chiave stabile per ritrovare il PLC in un progetto riaperto.
        /// Formato: DeviceName|DeviceItemName|CpuName
        /// </summary>
        public string UniqueKey { get; set; }

        public List<PlcBlockInfo> Blocks { get; set; } = new List<PlcBlockInfo>();
        public List<TagTableInfo> TagTables { get; set; } = new List<TagTableInfo>();
        public List<TechnologyObjectInfo> TechnologyObjects { get; set; } = new List<TechnologyObjectInfo>();
        public List<PlcTypeInfo> PlcTypes { get; set; } = new List<PlcTypeInfo>();

        public override string ToString()
        {
            return $"{DeviceName} / {CpuName} ({DeviceItemName})";
        }
    }

    /// <summary>
    /// Rappresenta un blocco di programma (FB, FC, DB, OB, ecc.)
    /// </summary>
    public sealed class PlcBlockInfo
    {
        public string Name { get; set; }
        public string Type { get; set; }

        /// <summary>
        /// Percorso cartella dentro Program Blocks, separato da '/'
        /// Es: "MyFolder/SubFolder"
        /// </summary>
        public string Path { get; set; }

        public override string ToString()
        {
            return $"[{Type}] {Name}";
        }
    }

    /// <summary>
    /// Rappresenta una Tag Table PLC
    /// </summary>
    public sealed class TagTableInfo
    {
        public string Name { get; set; }

        /// <summary>
        /// Percorso gruppo TIA, stile "GroupA/GroupB"
        /// </summary>
        public string Path { get; set; }

        public override string ToString()
        {
            if (string.IsNullOrWhiteSpace(Path)) return Name ?? "";
            return (Path + "/" + (Name ?? "")).Trim('/');
        }
    }

    /// <summary>
    /// Rappresenta un Technology Object (drive, asse, motion, ecc.)
    /// </summary>
    public sealed class TechnologyObjectInfo
    {
        public string Name { get; set; }

        /// <summary>
        /// Percorso gruppo TIA (se disponibile), stile "GroupA/GroupB"
        /// </summary>
        public string Path { get; set; }

        public override string ToString()
        {
            if (string.IsNullOrWhiteSpace(Path))
                return Name ?? "(TO)";
            return Path + "/" + (Name ?? "(TO)");
        }
    }

    /// <summary>
    /// Rappresenta un PLC Type (UDT / User-Defined Type)
    /// </summary>
    public sealed class PlcTypeInfo
    {
        public string Name { get; set; }
        public string Path { get; set; }
        public string Type { get; set; }

        public override string ToString()
        {
            if (string.IsNullOrWhiteSpace(Path)) return Name ?? "";
            return (Path + "/" + (Name ?? "")).Trim('/');
        }
    }
}