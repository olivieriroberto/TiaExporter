# TIA Openness Exporter + Git Versioning

Strumento per esportare automaticamente progetti **Siemens TIA Portal** in formato XML/SCL e versionarli con **Git**.

**Problema risolto:** Tenere traccia delle modifiche al PLC senza confusione su "qual è l'ultima versione" e "chi ha modificato cosa".

---

## 🎯 Caratteristiche

✅ **Export automatico** di:
- Blocchi programma (FB, FC, OB, DB) in XML o SCL
- Tag Tables (variabili PLC)
- Technology Objects (assi, drive, motion)
- PLC Types (UDT - User Defined Types)

✅ **Versioning Git integrato:**
- Commit automatico dopo ogni export con timestamp e utente
- Cronologia completa delle modifiche
- Backup su server remoto (GitHub/GitLab/Bitbucket)

✅ **Pruning automatico:** Cancella file obsoleti per mantenere sincronizzazione con TIA

---

## 📋 Requisiti

### Software necessario:
1. **Windows 10/11**
2. **TIA Portal V17/V18/V19/V20** installato
3. **Git for Windows** ([Download](https://git-scm.com/download/win))
4. **.NET Framework 4.7.2+** (solitamente già presente)

### Librerie TIA Openness:
Le DLL TIA Openness devono essere referenziate nel progetto:
- `Siemens.Engineering.dll`
- `Siemens.Engineering.Hmi.dll` (opzionale)

Posizione tipica: `C:\Program Files\Siemens\Automation\Portal V18\PublicAPI\V18\`

---

## 🚀 Quick Start (Prima volta)

### 1️⃣ Setup Git

1. Scarica e installa [Git for Windows](https://git-scm.com/download/win)
2. Durante installazione, lascia tutto di default
3. Apri **CMD** e configura Git:
   ```bash
   git config --global user.name "Tuo Nome"
   git config --global user.email "tua.email@azienda.com"
   ```

### 2️⃣ Setup Applicazione

1. Compila il progetto in **Visual Studio** (Release mode)
2. Esegui `TiaOpennessExporterWinForms.exe`
3. **Prima configurazione:**
   - Click **Browse** → Seleziona progetto TIA (`.ap18`, `.ap20`, ecc.)
   - Click **Browse** → Scegli cartella export (es: `C:\TIA_Exports`)
   - Click **Init Repo** → Inizializza Git

### 3️⃣ Primo Export

1. Click **Scan** → Aspetta che scansioni il progetto
2. Seleziona il PLC dal menu a tendina
3. (Opzionale) Filtra blocchi con la casella **Search**
4. Click **Export** → Vedi nel log:
   ```
   [16:30:45] Export done. Exported: 125, Errors: 0
   [16:30:46] GIT: Auto-commit in progress...
   [16:30:47] GIT: ✓ Changes saved to history
   ```

---

## 📖 Guida d'uso

### 🔍 Workflow quotidiano

```
┌─────────────────────────────────────────┐
│ 1. Apri TIA Portal                      │
│ 2. Fai modifiche al programma PLC       │
│ 3. Salva progetto TIA                   │
└──────────────┬──────────────────────────┘
               ↓
┌─────────────────────────────────────────┐
│ 4. Apri TIA Exporter                    │
│ 5. Click "Scan"                         │
│ 6. Click "Export"                       │
│    → Git salva AUTOMATICAMENTE          │
└──────────────┬──────────────────────────┘
               ↓
┌─────────────────────────────────────────┐
│ 7. (Opzionale) Click "☁️ Backup Cloud"  │
│    → Invia modifiche al server Git      │
└─────────────────────────────────────────┘
```

### 📜 Vedere la cronologia modifiche

1. Click **📜 Cronologia**
2. Vedi tabella con:
   - **ID**: Codice univoco versione (es: `a3f2b1c`)
   - **Utente**: Chi ha fatto la modifica
   - **Data**: Quando è stata fatta
   - **Descrizione**: Cosa è stato modificato

### ⏪ Tornare a una versione precedente

#### Metodo 1: Interfaccia grafica (consigliato)
1. Installa [GitKraken](https://www.gitkraken.com/) o [SourceTree](https://www.sourcetreeapp.com/)
2. Apri la cartella export
3. Right-click su commit → "Checkout"

#### Metodo 2: Linea di comando
1. Click **📜 Cronologia** → Copia **ID** (es: `a3f2b1c`)
2. Apri **CMD** nella cartella export
3. Esegui:
   ```bash
   git checkout a3f2b1c .
   ```
4. I file tornano alla versione vecchia
5. Per tornare all'ultima versione:
   ```bash
   git checkout main .
   ```

### ☁️ Backup su server remoto (GitHub/GitLab)

#### Setup (una volta sola):

1. Crea repository su GitHub/GitLab/Bitbucket:
   - GitHub: [https://github.com/new](https://github.com/new)
   - Nome: `tia-project-backup`
   - Visibilità: **Private** (importante!)

2. Copia URL repository (es: `https://github.com/tuoaccount/tia-project-backup.git`)

3. In TIA Exporter:
   - Click **Set Remote**
   - Incolla URL
   - Click OK

#### Uso quotidiano:

- Dopo export, click **☁️ Backup Cloud** per inviare modifiche al server
- Prima volta richiede credenziali GitHub/GitLab

---

## 🔧 Funzionalità dettagliate

### Pannello "Project"
- **TIA Project:** Seleziona file progetto (`.ap18`, `.ap20`, ecc.)
- **Export folder:** Cartella dove salvare i file esportati

### Pannello "Scan"
- **Scan:** Analizza progetto TIA e trova tutti i PLC
- **PLC target:** Seleziona quale PLC esportare
- **Readme:** Apre questo file

### Pannello "Blocks"
- **Search:** Filtra blocchi per nome/tipo
- **Select all:** Seleziona/deseleziona tutti i blocchi visibili
- **Export only selected:** Se spuntato, esporta solo blocchi selezionati

**Tabs:**
- **Blocks list:** Vista lista semplice
- **PLC Explorer:** Vista ad albero con Blocks, Tags, TO, UDT

### Pannello "Git Version Control"
- **Init Repo:** Inizializza Git (prima volta)
- **Set Remote:** Configura server backup (GitHub/GitLab)
- **📜 Cronologia:** Mostra tutte le modifiche salvate
- **Status:** Mostra file modificati non ancora committati
- **☁️ Backup Cloud:** Invia modifiche al server remoto

### Pannello "Log"
Mostra tutte le operazioni in corso:
```
[16:30:45] Scanning project: C:\Projects\MyPlant.ap18
[16:30:47] Scan done. PLCs found: 1
[16:30:50] Export started. Target: C:\TIA_Exports
[16:31:15] OK: Exported SCL FB Main_Control
[16:31:16] OK: Exported TagTable 'Tabella delle variabili standard'
[16:31:17] GIT: ✓ Changes saved to history
```

---

## 📁 Struttura cartelle export

```
C:\TIA_Exports\
└── PLC_S71500_ET200MP_station_1_PLC_21986\
    ├── ProgramBlocks\
    │   ├── FB_Main_Control.scl
    │   ├── FC_Safety_Check.xml
    │   └── Alarms\
    │       └── FB_AlarmHandler.xml
    ├── PlcTags\
    │   ├── TagTable_Tabella delle variabili standard.xml
    │   └── Safety\
    │       └── TagTable_Safety_Tags.xml
    ├── TechnologyObjects\
    │   ├── TO_Axis_X.xml
    │   └── TO_Drive_Main.xml
    └── PlcTypes\
        ├── UDT_AlarmData.xml
        └── UDT_RecipeStruct.xml
```

---

## 🛡️ Cosa viene versionato e cosa NO

### ✅ Versionato (leggero, diff-friendly):
- File XML dei blocchi
- File SCL (codice sorgente blocchi)
- Tag Tables XML
- Technology Objects XML
- UDT XML

### ❌ NON versionato (troppo pesante):
- File binari TIA (`.ap18`, `.zap18`, ecc.) → Aggiunto in `.gitignore`
- File temporanei (`.tmp`, `.bak`)

**Motivo:** I file binari TIA sono compressi e Git non può fare diff. Inoltre pesano centinaia di MB.

---

## 🐛 Risoluzione problemi

### ❌ "Git not found" / "git non è riconosciuto"
**Soluzione:** Installa [Git for Windows](https://git-scm.com/download/win) e riavvia l'applicazione.

### ❌ "Project file not found"
**Soluzione:** Chiudi TIA Portal prima di fare Scan. TIA blocca il file quando è aperto.

### ❌ "Errore cronologia: fatal invalid object name"
**Soluzione:** Non ci sono ancora commit. Fai prima un Export per creare la prima versione.

### ❌ Export lento (> 5 minuti)
**Possibili cause:**
- Progetto molto grande (1000+ blocchi)
- Antivirus che scansiona ogni file creato
- Disco lento (HDD invece di SSD)

**Soluzione:** Aggiungi cartella export alle esclusioni antivirus.

### ❌ "ERROR: TagTable export failed"
Alcuni tag tables con caratteri speciali nel nome possono dare errore. Rinominali in TIA Portal.

### ❌ File TO/Tags/UDT cancellati dopo export
**Soluzione:** Usa la versione aggiornata del codice con il fix `expectedFiles.Add()`.

---

## 🔐 Best Practices

### 1️⃣ Commit frequenti
✅ **Fai export dopo ogni modifica importante**
- Prima di testare in campo
- Prima di consegnare al cliente
- Ogni venerdì sera

❌ **Non aspettare settimane** tra un export e l'altro

### 2️⃣ Messaggi commit chiari
Il commit automatico include:
- Nome utente Windows
- Timestamp
- Numero blocchi esportati

Se vuoi messaggi personalizzati, modifica manualmente:
```bash
git commit --amend -m "Fix critico: corretto allarme sicurezza"
```

### 3️⃣ Backup remoto regolare
✅ **Usa "Backup Cloud" almeno 1 volta a settimana**

Se il PC si rompe, hai tutto al sicuro sul server.

### 4️⃣ Non modificare file esportati manualmente
❌ **Mai editare XML/SCL esportati**

Modifiche vanno fatte in TIA Portal, poi ri-esportate.

---

## 🆘 Supporto e contributi

### Problemi noti
Vedi sezione **Issues** su GitHub (se pubblicato) o contatta sviluppatore.

### Miglioramenti futuri
- [ ] Diff visuale integrato (mostrare differenze tra versioni)
- [ ] Export differenziale (solo blocchi modificati)
- [ ] Integrazione CI/CD per validazione automatica
- [ ] Supporto progetti multi-PLC simultanei

---

## 📜 Changelog

### v1.0.0 - 2025-01-20
- ✅ Export blocchi, tag, TO, UDT
- ✅ Commit Git automatico dopo export
- ✅ Cronologia modifiche con interfaccia grafica
- ✅ Pruning automatico file obsoleti
- ✅ Backup cloud (GitHub/GitLab)
- ✅ Fix bug `expectedFiles` per TO/Tags/UDT

---

## 📄 Licenza

Progetto interno aziendale. Tutti i diritti riservati.

---

## 👤 Autori

Sviluppo iniziale: [Tuo Nome]  
Supporto Git workflow: Claude (Anthropic)

---

## 📞 Contatti

Per domande o supporto:
- Email: [tua.email@azienda.com]
- Teams: [canale team]

---

**Ultimo aggiornamento:** 2025-01-20