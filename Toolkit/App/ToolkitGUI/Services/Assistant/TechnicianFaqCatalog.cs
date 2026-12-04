using System;
using System.Collections.Generic;

namespace ToolkitGUI.Services.Assistant
{
    /// <summary>
    /// Built-in, CDE-grounded Technician FAQ and technical glossary indexed alongside Docs\UserGuide.
    /// </summary>
    internal static class TechnicianFaqCatalog
    {
        public static IEnumerable<KnowledgeArticle> GetBuiltInFaqs()
        {
            yield return Faq(
                "Technician FAQ — Networking",
                "What happens when third-party VPN/proxy/firewall Winsock LSP hooks are removed?",
                "Resetting Winsock (`netsh winsock reset`) rebuilds the Windows Sockets catalog back to clean Microsoft defaults. If a third-party VPN, proxy, or firewall client relied on a legacy Layered Service Provider (LSP) hook, that app may lose filtering/tunneling until you repair or reinstall it (most modern Windows 10/11 VPNs and firewalls use WFP drivers instead). Reboot the PC after resetting Winsock.",
                "winsock", "lsp", "hooks", "vpn", "proxy", "firewall", "netsh", "reboot", "networking", "fastfixes");

            yield return Faq(
                "Technician FAQ — Repair Workflow",
                "Fast Fixes vs. OS Repair: which should I run first?",
                "Use Fast Fixes for quick, targeted single-issue repairs (releasing/renewing IP, flushing DNS, enabling Windows Update/BITS/Defender, resetting Winsock or browser state). Use OS Repair (SFC, DISM, full Network Stack Reset, or Windows Update Repair) when system files or the Windows component store are corrupted, or when Fast Fixes didn't resolve the symptom.",
                "fast", "fixes", "os", "repair", "sfc", "dism", "first", "difference", "workflow");

            yield return Faq(
                "Technician FAQ — Networking",
                "When should I disable IPv6 vs. reset Winsock or renew IP?",
                "Start with Release & Renew IP (`ipconfig /release` + `/renew`) for DHCP/no-internet issues, or Reset Winsock if internet broke after malware/VPN removal. Only use Disable IPv6 when troubleshooting specific IPv6 routing/ISP conflicts, because DirectAccess, some VPNs, and local Windows services depend on IPv6.",
                "ipv6", "winsock", "ip", "dhcp", "renew", "network", "dns", "caution");

            yield return Faq(
                "Technician FAQ — Services",
                "What does BITS do and why does Windows Update need it?",
                "Background Intelligent Transfer Service (BITS) transfers Windows Update, Microsoft Store, and Defender definition downloads in the background using idle bandwidth. If malware or tweakers disable `BITS` or `wuauserv`, Windows Update stalls; enabling both in Fast Fixes restores update downloads.",
                "bits", "wuauserv", "windows", "update", "service", "stalled", "downloads");

            yield return Faq(
                "Technician FAQ — Backup & Imaging",
                "Robocopy Copy vs. Mirror (/MIR) and Dry Run (/L) explained",
                "Standard Robocopy Copy adds and updates files in the destination without deleting anything. Mirror (`/MIR`) makes the destination an exact clone by deleting any files/folders in the destination that no longer exist in the source — always target a dedicated backup subfolder (never a drive root or OS folder) and run Dry Run (`/L`) first to preview changes with zero writes.",
                "robocopy", "copy", "mirror", "mir", "dry", "run", "backup", "purge", "delete");

            yield return Faq(
                "Technician FAQ — Storage Recovery",
                "GPT vs. MBR vs. Protective MBR explained",
                "GPT (GUID Partition Table) is the modern UEFI partition layout that stores both a Primary GPT at the start of the disk and a redundant Backup GPT at the end. MBR (Master Boot Record) is the legacy 4-partition table. GPT disks also keep a Protective MBR in LBA 0 so legacy tools don't overwrite the disk; a Protective MBR mismatch can cause Windows to show a healthy GPT disk as RAW.",
                "gpt", "mbr", "protective", "partition", "raw", "uefi", "lba", "storage");

            yield return Faq(
                "Technician FAQ — Storage Recovery",
                "NTFS VBR, Backup VBR, and $MFT explained",
                "The NTFS Volume Boot Record (VBR) at the start of a partition tells Windows the cluster size, volume size, and where `$MFT` (Master File Table) begins. NTFS stores a redundant Backup VBR at the last sector of the volume; if the primary VBR is damaged while Backup VBR is intact, Storage Recovery can restore it without touching user files. `$MFT` indexes every file and folder on the NTFS volume.",
                "vbr", "ntfs", "backup", "mft", "boot", "sector", "raw", "filesystem", "storage");

            yield return Faq(
                "Technician FAQ — Storage Recovery",
                "When to use File Extraction ($MFT scan) vs. Guided Partition Repair",
                "Always capture a read-only Raw Metadata Snapshot first. Use Guided Partition/VBR Repair when Primary GPT or Primary VBR is damaged while the Backup copy is verified intact. If `$MFT` itself is damaged, or if you want zero writes to a failing drive, use File Extraction (`Scan $MFT for Recoverable Files`) or create a resumable `.img` disk image first.",
                "extraction", "mft", "guided", "repair", "snapshot", "image", "img", "recovery");

            yield return Faq(
                "Technician FAQ — Storage Recovery",
                "Why take a Raw Metadata Snapshot before any disk repair?",
                "A Raw Metadata Snapshot is a strictly read-only binary capture of the disk's original MBR, Primary/Backup GPT headers, and NTFS VBR sectors. Taking it before any guided write repair gives you an exact forensic record and rollback baseline if the repair doesn't produce the expected layout.",
                "snapshot", "raw", "metadata", "before", "repair", "rollback", "backup");

            yield return Faq(
                "Technician FAQ — Storage Recovery",
                "BitLocker (-FVE-FS-) encrypted volumes in Storage Recovery",
                "If Storage Recovery detects an `-FVE-FS-` signature, the partition is BitLocker-encrypted. Partition/VBR headers cannot be parsed as plain NTFS until unlocked with the 48-digit BitLocker recovery key; never run unencrypted filesystem repairs or chkdsk against a locked BitLocker volume.",
                "bitlocker", "fve", "encrypted", "recovery", "key", "locked", "storage");

            yield return Faq(
                "Technician FAQ — File Manager",
                "Why are files in $RECYCLE.BIN named $I and $R with random letters?",
                "Windows renames recycled items with a 6-character ID to avoid name collisions: `$Ixxxxxx` stores the original filename, original folder path, size, and deletion timestamp, while `$Rxxxxxx` holds the actual deleted file/folder data. CDE File Manager automatically pairs `$I` and `$R` files to display friendly original names (and flags orphaned `$I` metadata stubs).",
                "recycle", "bin", "$i", "$r", "weird", "names", "sid", "stub", "filemanager");

            yield return Faq(
                "Technician FAQ — File Manager",
                "Why are there empty 0 B GUID folders in AppData\\Local\\Temp?",
                "Windows, .NET/Visual Studio, browsers, and installers create random GUID-named staging folders inside `AppData\\Local\\Temp` to unpack or compile temporary files. When finished, they delete the contents but often leave the empty `0 B` folder shell behind. They are safe to delete via Temp File Cleaner or File Manager (Windows skips any folder currently in use).",
                "empty", "guid", "temp", "folders", "0 b", "appdata", "staging", "delete");

            yield return Faq(
                "Technician FAQ — File Manager",
                "What is System Volume Information and why shouldn't I delete it?",
                "`System Volume Information` is a protected Windows folder on each drive that stores System Restore points, Volume Shadow Copies (VSS), and drive indexing/tracking metadata. Deleting it destroys restore points and shadow copies.",
                "system", "volume", "information", "restore", "shadow", "vss", "protected");

            yield return Faq(
                "Technician FAQ — Cleanup",
                "Temp File Cleaner vs. Post-Op Cleanup: what is the difference?",
                "Temp File Cleaner scans drives and user profiles for temporary/cache directories (`User Temp`, `Windows Temp`, `SoftwareDistribution\\Download`, crash dumps) to reclaim disk space. Post-Op Cleanup runs post-remediation resets after malware removal (flushing DNS, resetting proxy, restoring hosts file, repairing `.exe`/`.lnk` associations, restoring default Windows services, and clearing shell icon caches).",
                "temp", "cleaner", "post-op", "postop", "cleanup", "difference", "cache");

            yield return Faq(
                "Technician FAQ — File Manager",
                "Is Windows.old safe to delete?",
                "`Windows.old` holds the previous Windows installation saved after a feature upgrade or in-place reinstall. It is safe to delete to reclaim disk space only after you confirm no personal files need to be recovered from `Windows.old\\Users` and you no longer need to roll back to the previous Windows version.",
                "windows.old", "rollback", "upgrade", "delete", "space");

            yield return Faq(
                "Technician FAQ — Diagnostics",
                "CHU Pre-Boot vs. Windows Diag & Repair: when to use each",
                "Windows Diag & Repair runs inside Windows/WinPE for fast Quick/Extended hardware triage alongside CST malware scanning. Core Hardware Utility (CHU) boots bare-metal via rEFInd before Windows loads, giving full RAM, CPU, and physical storage coverage without OS memory locks — use CHU for intermittent BSODs, partial Windows memory coverage, or unbootable PCs.",
                "chu", "pre-boot", "preboot", "diag", "repair", "difference", "ram", "memory", "coverage");

            yield return Faq(
                "Technician FAQ — S.M.A.R.T.",
                "S.M.A.R.T. Reallocated, Pending, and Uncorrectable sectors explained",
                "Reallocated Sectors were bad sectors already remapped to spare sectors. Current Pending Sectors are unstable sectors waiting to be remapped (often causing freezes). Uncorrectable Sectors could not be recovered by ECC. Any non-zero or rising count on Pending or Uncorrectable sectors means back up data immediately and plan drive replacement.",
                "smart", "reallocated", "pending", "uncorrectable", "sectors", "hdd", "failing");

            yield return Faq(
                "Technician FAQ — S.M.A.R.T.",
                "NVMe Percentage Used, Available Spare, and Media Errors explained",
                "NVMe `Percentage Used` estimates flash endurance consumed vs. the manufacturer's rated lifespan (100% means rated endurance reached, though drives can keep working). `Available Spare` shows remaining spare blocks; if it drops below `Available Spare Threshold` or `Media and Data Integrity Errors` rises above 0, back up immediately.",
                "nvme", "ssd", "percentage", "used", "spare", "media", "errors", "smart");

            yield return Faq(
                "Technician FAQ — Security",
                "CST Quarantine vs. Permanent Remove and Restore from Manifest",
                "Always use Quarantine Selected first in CST Scan Results: it isolates suspicious files safely and records a restore manifest so false positives can be undone via Restore from Manifest. Permanent Remove deletes files immediately without a quarantine backup.",
                "cst", "quarantine", "remove", "restore", "manifest", "false", "positive", "malware");

            yield return Faq(
                "Technician FAQ — Networking",
                "WinHTTP proxy vs. User Internet proxy explained",
                "Windows has two proxy layers: the User Internet proxy (used by browsers and WinINET apps) and the system-wide WinHTTP proxy (used by Windows Update, background services, and `.NET` services). Malware often hijacks one or both; Post-Op `Reset Proxy Settings` clears both back to direct connection defaults.",
                "winhttp", "proxy", "internet", "reset", "post-op", "hijack");

            yield return Faq(
                "Technician FAQ — Post-Op Cleanup",
                "What does Restore Hosts File back up and remove?",
                "Restore Hosts File creates a backup of `C:\\Windows\\System32\\drivers\\etc\\hosts` first, asks for confirmation, and replaces it with clean Microsoft defaults. This removes malicious domain redirects, but also removes any intentional ad-block lists or local dev host entries (which you can recover from the backup if needed).",
                "hosts", "file", "restore", "backup", "ad-block", "redirects", "post-op");

            yield return Faq(
                "Technician FAQ — Post-Op Cleanup",
                "Why does Restart Explorer close open File Explorer windows?",
                "Restart Explorer terminates and relaunches `explorer.exe` so Windows reloads the desktop shell, taskbar, file associations, and newly cleared icon/thumbnail cache databases. Because `explorer.exe` hosts File Explorer windows, open folder windows close briefly during the restart (no files are deleted).",
                "restart", "explorer", "windows", "close", "taskbar", "flash", "icon", "cache");

            yield return Faq(
                "Technician FAQ — OS Repair",
                "How to fix DISM error 0x800f081f (source files not found)",
                "DISM `0x800f081f` means Windows Update could not download repair files for the component store. Mount a Windows ISO matching the PC's exact edition and build (e.g., Windows 11 24H2 or Windows 10 22H2), run DISM Image Repair again in OS Repair, click Yes when prompted, and select `sources\\install.wim` (or `install.esd`) from the mounted ISO.",
                "dism", "0x800f081f", "source", "files", "install.wim", "iso", "repair");

            yield return Faq(
                "Technician FAQ — Environment",
                "Which CDE tools work offline in WinPE vs. live Windows only?",
                "In WinPE, offline-capable tools run without OS locks: Storage Recovery, File Manager, Temp File Cleaner, Bootloader Repair, offline OS Repair (SFC/DISM against offline Windows), Offline Administrator (Tools Library), Fast Fixes offline registry/boot items, and Hosts File Restore. Live-Windows-only tools include Windows Defender scans, live Services/Startup/Proxy/DNS resets, and Uninstall Manager.",
                "winpe", "offline", "live", "windows", "environment", "n/a", "applicable");

            yield return Faq(
                "Technician FAQ — Reports",
                "Where are CDE PDF/JSON reports and Work Orders saved?",
                "CDE saves structured JSON, HTML, and PDF workflow reports and Work Order timelines under the toolkit's Reports/Data directory (and lets you open the latest PDF directly via Open PDF Report in supported views or the Dashboard).",
                "reports", "pdf", "json", "work", "order", "saved", "where", "location");

            yield return Faq(
                "Technician FAQ — Work Orders",
                "Generate Work Order vs. Export Field Feedback Zip: what is the difference?",
                "Generate Work Order starts a tracked client repair case (storing client info, notes, symptom guidance, and timeline, and generating a printable PDF report on close). Export Field Feedback Zip bundles an existing case's diagnostic artifacts, timeline, scrubbed work order JSON (no phone number), and logs into a local .zip under CDE\\Runtime\\Data\\exports\\ for field support/troubleshooting (no cloud upload).",
                "work", "order", "generate", "export", "field", "feedback", "zip", "bundle", "case", "report", "support", "dashboard");

            yield return Faq(
                "Technician FAQ — Uninstall Manager",
                "Why is the Uninstall button greyed out, and what is a parent uninstaller?",
                "A greyed-out Uninstall button means the program's Add/Remove Programs registry entry has no UninstallString or QuietUninstallString — it does not mean Windows requires the app. This happens for two reasons: (1) Suite sub-components (such as NVIDIA CUDA modules, Visual Studio packages, or Adobe helpers) are managed by a parent uninstaller — look for the main suite entry in Uninstall Manager, Windows Settings > Installed apps, or the vendor's main installer/cleanup utility to remove them cleanly together. (2) Orphaned or broken entries from a partial uninstall have no uninstaller left; use Force Remove to clear the stale registry entry and optionally delete leftover folders.",
                "uninstall", "greyed", "grayed", "disabled", "parent", "uninstaller", "cuda", "suite", "orphan", "force", "remove", "button");
        }

        private static KnowledgeArticle Faq(string chapter, string heading, string body, params string[] keywords)
        {
            var article = new KnowledgeArticle
            {
                Chapter = chapter,
                Heading = heading,
                Body = body
            };
            foreach (var kw in keywords)
            {
                if (!string.IsNullOrWhiteSpace(kw))
                    article.Keywords.Add(kw);
            }
            return article;
        }
    }
}
