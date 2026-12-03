using System;
using System.Collections.Generic;
using System.IO;
using ToolkitGUI.Models;
using ToolkitGUI.Models.Assistant;
using ToolkitGUI.Services.Assistant;
using Xunit;

namespace ToolkitGUI.Tests;

public class AssistantEngineTests
{
    private sealed class FakeContextProvider : IAssistantContextProvider
    {
        public string ToolId => "StartupManager";
        public string ToolDisplayName => "Startup Manager";
        public IReadOnlyList<string> QuickPrompts => new[]
        {
            "Are checked items safe to disable?",
            "How does Startup Manager work?"
        };

        public List<AssistantContextItem> CheckedItems { get; } = new();
        public List<AssistantContextItem> LiveItems { get; } = new();

        public event EventHandler? ContextChanged;

        public IReadOnlyList<AssistantContextItem> GetCheckedItems() => CheckedItems;
        public IReadOnlyList<AssistantContextItem> GetAllItems() => LiveItems;

        public IReadOnlyList<AssistantContextItem> FindItemsByName(string query)
        {
            var matches = new List<AssistantContextItem>();
            foreach (var item in LiveItems)
            {
                if (!string.IsNullOrWhiteSpace(item.Title)
                    && query.Contains(item.Title, StringComparison.OrdinalIgnoreCase))
                {
                    matches.Add(item);
                }
            }
            return matches;
        }

        public void RaiseChanged() => ContextChanged?.Invoke(this, EventArgs.Empty);
    }

    [Fact]
    public void StartupEntryAdvisor_EssentialWindowsItem_ReturnsEssential()
    {
        var advisor = new StartupEntryAdvisor();
        var entry = new StartupEntry
        {
            Name = "SecurityHealth",
            Publisher = "Microsoft Corporation",
            IsSigned = true,
            SignedBy = "Microsoft Windows",
            SignedDisplay = "Microsoft Windows",
            FilePath = @"C:\Windows\System32\SecurityHealthSystray.exe"
        };

        var card = advisor.EvaluateStartupEntry(entry);

        Assert.Equal(AssistantVerdict.Essential, card.Verdict);
    }

    [Fact]
    public void StartupEntryAdvisor_KnownVendorUpdater_ReturnsSafeToDisable()
    {
        var advisor = new StartupEntryAdvisor();
        var entry = new StartupEntry
        {
            Name = "OneDrive",
            Publisher = "Microsoft Corporation",
            IsSigned = true,
            SignedBy = "Microsoft Corporation",
            SignedDisplay = "Microsoft Corporation",
            FilePath = @"C:\Users\Tech\AppData\Local\Microsoft\OneDrive\OneDrive.exe"
        };

        var card = advisor.EvaluateStartupEntry(entry);

        Assert.Equal(AssistantVerdict.SafeToDisable, card.Verdict);
    }

    [Fact]
    public void StartupEntryAdvisor_UnsignedTempEntry_ReturnsSuspicious()
    {
        var advisor = new StartupEntryAdvisor();
        var entry = new StartupEntry
        {
            Name = "UpdaterHelper32",
            IsSigned = false,
            SignedDisplay = "Unsigned",
            FilePath = @"C:\Users\Tech\AppData\Local\Temp\svchost_helper.exe"
        };

        var card = advisor.EvaluateStartupEntry(entry);

        Assert.Equal(AssistantVerdict.Suspicious, card.Verdict);
    }

    [Fact]
    public void StartupEntryAdvisor_HijackOrDeviatedEntry_ReturnsSuspicious()
    {
        var advisor = new StartupEntryAdvisor();
        var entry = new StartupEntry
        {
            Name = "CustomShell",
            IsDeviated = true,
            DeviationReason = "Shell value modified",
            IsHijackSuspicious = true,
            FilePath = @"C:\ProgramData\bad\shell.exe"
        };

        var card = advisor.EvaluateStartupEntry(entry);

        Assert.Equal(AssistantVerdict.Suspicious, card.Verdict);
    }

    [Fact]
    public void KnowledgeBaseService_LoadsUserGuideAndSupportsSynonyms()
    {
        var kb = new KnowledgeBaseService();

        var startupResults = kb.Search("How does Startup Manager work?", "StartupManager");
        Assert.NotEmpty(startupResults);

        var bsodResults = kb.Search("bsod");
        Assert.NotEmpty(bsodResults);
    }

    [Fact]
    public void AssistantEngine_EvaluatesCheckedItemsWhenPresent()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        var entry = new StartupEntry
        {
            Name = "Spotify",
            IsSigned = true,
            SignedDisplay = "Spotify AB",
            FilePath = @"C:\Program Files\Spotify\Spotify.exe"
        };
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "StartupManager",
            ItemType = nameof(StartupEntry),
            Title = entry.Name,
            SourceObject = entry
        });

        var response = engine.Ask("Are checked items safe to disable?", provider);

        Assert.Single(response.Cards);
        Assert.Equal(AssistantVerdict.SafeToDisable, response.Cards[0].Verdict);
    }

    [Fact]
    public void AssistantEngine_EvaluatesNamedEntryWhenNothingChecked()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        var response = engine.Ask("Is OneDrive safe to disable?", provider);

        Assert.Single(response.Cards);
        Assert.Equal(AssistantVerdict.SafeToDisable, response.Cards[0].Verdict);
    }

    [Fact]
    public void AssistantEngine_HpScanToPcImpactQuestion_AnswersPrinterWillStillWork()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        var entry = new StartupEntry
        {
            Name = "HP ENVY Photo 7100 (NET)",
            Publisher = "HP Inc.",
            IsSigned = true,
            SignedDisplay = "HP Inc.",
            FilePath = @"C:\Program Files\HP\HP ENVY Photo 7100 series\Bin\ScanToPCActivationApp.exe"
        };
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "StartupManager",
            ItemType = nameof(StartupEntry),
            Title = entry.Name,
            SourceObject = entry
        });

        var response = engine.Ask("If I disable this startup entry will the printer stop working?", provider);

        Assert.Single(response.Cards);
        Assert.Equal(AssistantVerdict.SafeToDisable, response.Cards[0].Verdict);
        Assert.Equal("Rule: safe-hp-scantopc", response.Cards[0].SourceReference);
        Assert.Contains("printing will continue to work", response.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_ProcessAnalyzer_EvaluatesEssentialAndSuspicious()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "lsass.exe (PID 620)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "lsass.exe",
                ["Path"] = @"C:\Windows\System32\lsass.exe",
                ["Signed"] = "Yes"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "helper.exe (PID 4112)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "helper.exe",
                ["Path"] = @"C:\Users\Tech\AppData\Local\Temp\helper.exe",
                ["Signed"] = "No",
                ["RiskBand"] = "Warning"
            }
        });

        var response = engine.Ask("Are checked processes safe to terminate?", provider);

        Assert.Equal(2, response.Cards.Count);
        Assert.Equal(AssistantVerdict.Essential, response.Cards[0].Verdict);
        Assert.Equal(AssistantVerdict.Suspicious, response.Cards[1].Verdict);
    }

    [Fact]
    public void AssistantEngine_UninstallManager_ProtectsRuntimes()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "UninstallManager",
            ItemType = "InstalledProgram",
            Title = "Microsoft Visual C++ 2015-2022 Redistributable (x64)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "Microsoft Visual C++ 2015-2022 Redistributable (x64)",
                ["Publisher"] = "Microsoft Corporation"
            }
        });

        var response = engine.Ask("Are checked programs safe to uninstall?", provider);

        Assert.Single(response.Cards);
        Assert.Equal(AssistantVerdict.Essential, response.Cards[0].Verdict);
    }

    [Fact]
    public void AssistantEngine_SmartAnalyzer_FlagsWarningReallocatedSectors()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "SmartAnalyzer",
            ItemType = "SmartAttribute",
            Title = "Reallocated Sectors Count",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "Reallocated Sectors Count",
                ["Status"] = "Warning",
                ["Raw"] = "12"
            }
        });

        var response = engine.Ask("Explain checked S.M.A.R.T. attributes", provider);

        Assert.Single(response.Cards);
        Assert.Equal(AssistantVerdict.Caution, response.Cards[0].Verdict);
        Assert.Contains("Back up", response.Cards[0].Recommendation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_SmartAnalyzer_IsolatedWarnWithZeroCompanionErrors_GivesMeasuredWorryAnswer()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "SmartAnalyzer",
            ItemType = "SmartAttribute",
            Title = "Reported Uncorrectable Errors",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "Reported Uncorrectable Errors",
                ["Status"] = "Warn",
                ["Raw"] = "1",
                ["CompanionSectorErrors"] = "None"
            }
        });

        var response = engine.Ask("should I be worried about this?", provider);

        Assert.Single(response.Cards);
        Assert.Equal(AssistantVerdict.Caution, response.Cards[0].Verdict);
        Assert.Contains("Mild concern", response.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Other critical sector counters are currently 0", response.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_WholeListScan_FindsSafeToStopProcessesWhenNothingChecked()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "ToolkitGUI (PID 11540)",
            Metadata = new Dictionary<string, string> { ["Name"] = "ToolkitGUI.exe", ["Signed"] = "No" }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "lsass.exe (PID 620)",
            Metadata = new Dictionary<string, string> { ["Name"] = "lsass.exe", ["Signed"] = "Yes" }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "Spotify (PID 9012)",
            Metadata = new Dictionary<string, string> { ["Name"] = "Spotify.exe", ["Publisher"] = "Spotify AB", ["Signed"] = "Yes" }
        });

        var response = engine.Ask("is there anything in running processes that can safely be stopped?", provider);

        Assert.Single(response.Cards);
        Assert.Equal("Spotify (PID 9012)", response.Cards[0].Title);
        Assert.Equal(AssistantVerdict.SafeToDisable, response.Cards[0].Verdict);
    }

    [Fact]
    public void KnowledgeBaseService_StripsMarkdownTablePipesAndDividers()
    {
        var kb = new KnowledgeBaseService();
        var results = kb.Search("What is included", "ProcessAnalyzer");

        Assert.NotEmpty(results);
        Assert.DoesNotContain("|---", results[0].Summary);
        Assert.DoesNotContain("|", results[0].Summary);
    }

    [Fact]
    public void AssistantEngine_ProcessAnalyzer_ProtectsAntivirusAndCautionProcesses()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "MBAMService (PID 5344)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "MBAMService",
                ["RiskBand"] = "Caution"
            }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "Malwarebytes (PID 6728)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "Malwarebytes",
                ["Publisher"] = "Malwarebytes",
                ["Path"] = @"C:\Program Files\Malwarebytes\Anti-Malware\Malwarebytes.exe"
            }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "NVIDIA Overlay (PID 14304)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "NVIDIA Overlay",
                ["Publisher"] = "NVIDIA Corporation",
                ["Path"] = @"C:\Program Files\NVIDIA Corporation\NVIDIA App\CEF\NVIDIA Overlay.exe"
            }
        });

        var response = engine.Ask("is there anything in running processes that can safely be stopped?", provider);

        Assert.Single(response.Cards);
        Assert.Equal("NVIDIA Overlay (PID 14304)", response.Cards[0].Title);
    }

    [Fact]
    public void AssistantEngine_ProcessAnalyzer_ExplainsWindowsShellComponentsAndParentProcess()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "TextInputHost (PID 18780)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "TextInputHost",
                ["Path"] = @"C:\WINDOWS\SystemApps\MicrosoftWindows.Client.CBS_cw5n1h2txyewy\TextInputHost.exe",
                ["ParentName"] = "svchost.exe (PID 1020)",
                ["Publisher"] = "Microsoft Corporation"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "StartMenuExperienceHost (PID 15764)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "StartMenuExperienceHost",
                ["Path"] = @"C:\Windows\SystemApps\Microsoft.Windows.StartMenuExperienceHost_cw5n1h2txyewy\StartMenuExperienceHost.exe",
                ["ParentName"] = "svchost.exe (PID 1020)",
                ["Publisher"] = "Microsoft Corporation"
            }
        });

        var response = engine.Ask("Explain checked processes", provider);

        Assert.Equal(2, response.Cards.Count);
        Assert.All(response.Cards, c => Assert.Equal(AssistantVerdict.KeepRecommended, c.Verdict));
        Assert.Contains("touch keyboard", response.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Start Menu", response.Cards[1].Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(response.Cards[0].Evidence, e => e.StartsWith("Launched by: svchost.exe", StringComparison.Ordinal));
    }

    [Fact]
    public void AssistantEngine_ProcessAnalyzer_IncludesCuratedAndAutomaticKeepOffNotes()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "CrossDeviceService (PID 13488)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "CrossDeviceService",
                ["ParentName"] = "svchost (PID 1712)",
                ["CommandLine"] = @"""C:\Program Files\WindowsApps\MicrosoftWindows.CrossDevice\CrossDeviceService.exe"" -RegisterProcessAsComServer -Embedding"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "VendorHelper (PID 4200)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "VendorHelper",
                ["ParentName"] = "svchost (PID 1712)",
                ["CommandLine"] = @"""C:\Program Files\Vendor\VendorHelper.exe"" -Embedding"
            }
        });

        var response = engine.Ask("Are checked processes safe to terminate?", provider);

        Assert.Equal(2, response.Cards.Count);
        Assert.Contains("Mobile devices", response.Cards[0].Recommendation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("svchost/COM", response.Cards[1].Recommendation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_UninstallManager_BloatwareScanFlagsOnlyTrueBloatware()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "UninstallManager",
            ItemType = "InstalledProgram",
            Title = "Copilot",
            Metadata = new Dictionary<string, string> { ["Name"] = "Copilot", ["Publisher"] = "Microsoft Corporation" }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "UninstallManager",
            ItemType = "InstalledProgram",
            Title = "CCleaner",
            Metadata = new Dictionary<string, string> { ["Name"] = "CCleaner", ["Publisher"] = "Piriform" }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "UninstallManager",
            ItemType = "InstalledProgram",
            Title = "Adobe Genuine Service",
            Metadata = new Dictionary<string, string> { ["Name"] = "Adobe Genuine Service", ["Publisher"] = "Adobe Inc." }
        });
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "UninstallManager",
            ItemType = "InstalledProgram",
            Title = "OneLaunch",
            Metadata = new Dictionary<string, string> { ["Name"] = "OneLaunch", ["Publisher"] = "OneLaunch Technologies" }
        });

        var response = engine.Ask("Is there any bloatware apps installed?", provider);

        Assert.Single(response.Cards);
        Assert.Equal("OneLaunch", response.Cards[0].Title);
        Assert.Equal("BLOATWARE / PUP", response.Cards[0].VerdictLabel);
    }

    [Fact]
    public void AssistantEngine_SystemHealth_ReportsNoConcernsWhenAllPassAndFlagsWarnings()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "SystemHealth",
            ItemType = "HealthFinding",
            Title = "CPU Load Snapshot",
            Metadata = new Dictionary<string, string> { ["Name"] = "CPU Load Snapshot", ["Status"] = "Pass" }
        });

        var cleanResponse = engine.Ask("are there any health concerns on this PC?", provider);
        Assert.Empty(cleanResponse.Cards);
        Assert.Contains("no suspicious or warning items", cleanResponse.Text, StringComparison.OrdinalIgnoreCase);

        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "SystemHealth",
            ItemType = "HealthFinding",
            Title = "Disk Free Space",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "Disk Free Space",
                ["Status"] = "Warn",
                ["Overview"] = "Drive C: is at 94% capacity."
            }
        });

        var warnResponse = engine.Ask("are there any health concerns on this PC?", provider);
        Assert.Single(warnResponse.Cards);
        Assert.Equal(AssistantVerdict.Caution, warnResponse.Cards[0].Verdict);
    }

    [Fact]
    public void AssistantEngine_CstScan_IdentifiesDevBuildFalsePositiveAndHashIocThreat()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "CstScan",
            ItemType = "CstFinding",
            Title = "xunit.analyzers.dll",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "xunit.analyzers.dll",
                ["Severity"] = "Low",
                ["Detector"] = "SignerTrust",
                ["Warning"] = "Scope override",
                ["Confidence"] = "50%",
                ["Location"] = @"C:\Users\rmace\AppData\Local\Temp\VBCSCompiler\AnalyzerAssemblyLoader\xunit.analyzers.dll",
                ["IsSuppressed"] = "True"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "CstScan",
            ItemType = "CstFinding",
            Title = "payload.exe",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "payload.exe",
                ["Severity"] = "High",
                ["Detector"] = "HashIOC",
                ["Confidence"] = "95%",
                ["Location"] = @"C:\Users\rmace\AppData\Local\Temp\payload.exe",
                ["IsSuppressed"] = "False"
            }
        });

        var response = engine.Ask("Are checked findings false positives?", provider);

        Assert.Equal(2, response.Cards.Count);
        Assert.Equal("LIKELY BENIGN", response.Cards[0].VerdictLabel);
        Assert.Equal("QUARANTINE RECOMMENDED", response.Cards[1].VerdictLabel);
    }

    [Fact]
    public void AssistantEngine_PostOp_AllQuickPromptsRouteToDedicatedCards()
    {
        var engine = new AssistantEngine();
        var provider = new ToolkitGUI.ViewModels.PostOpViewModel();

        foreach (var prompt in provider.QuickPrompts)
        {
            var response = engine.Ask(prompt, provider);
            Assert.NotEmpty(response.Cards);
            Assert.All(response.Cards, c => Assert.Equal("Post-Op Cleanup Advisor", c.SourceReference));
        }

        var cacheReply = engine.Ask("Does Browser Cache Clear delete passwords?", provider);
        Assert.StartsWith("No —", cacheReply.Cards[0].Summary);

        var hostsReply = engine.Ask("What does Restore Hosts File change?", provider);
        Assert.Equal(AssistantVerdict.Caution, hostsReply.Cards[0].Verdict);
        Assert.Contains("backup", hostsReply.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);

        var winPeReply = engine.Ask("Which Post-Op tools work in WinPE?", provider);
        Assert.Equal("Restore Hosts File", winPeReply.Cards[0].Title);
        Assert.Contains(winPeReply.Cards[0].Evidence, e => e.Contains("WinPE support: Yes", StringComparison.OrdinalIgnoreCase));

        var servicesImpactReply = engine.Ask("Will anything break from running Restore Default Services?", provider);
        Assert.Equal("Restore Default Services", servicesImpactReply.Cards[0].Title);
        Assert.StartsWith("No —", servicesImpactReply.Cards[0].Summary);
    }

    [Fact]
    public void AssistantEngine_DiagAndRepair_AllQuickPromptsAndFailedTestsWork()
    {
        var engine = new AssistantEngine();
        var provider = new ToolkitGUI.ViewModels.DiagAndRepairViewModel();

        foreach (var prompt in provider.QuickPrompts)
        {
            var response = engine.Ask(prompt, provider);
            Assert.NotEmpty(response.Cards);
            Assert.All(response.Cards, c => Assert.Equal("Diag & Repair Advisor", c.SourceReference));
        }

        var symptomReply = engine.Ask("which profile should I run for a slow PC?", provider);
        Assert.Contains("Quick", symptomReply.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);

        var mmxReply = engine.Ask("What is the MMX test?", provider);
        Assert.Equal("MMX Test", mmxReply.Cards[0].Title);
        Assert.Contains("MMX", mmxReply.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("SIMD", mmxReply.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);

        var clearReply = engine.Ask("Are there any failed or warning tests?", provider);
        Assert.Equal("All Clear", clearReply.Cards[0].VerdictLabel);

        var firstTest = System.Linq.Enumerable.First(provider.TestTree, t => t.IsTest);
        firstTest.Status = "FAILED";
        firstTest.Detail = "Uncorrectable ECC read error on LBA 4096";

        var failReply = engine.Ask("Are there any failed or warning tests?", provider);
        Assert.Single(failReply.Cards);
        Assert.Equal(AssistantVerdict.Suspicious, failReply.Cards[0].Verdict);
        Assert.Equal("FAIL — Action Needed", failReply.Cards[0].VerdictLabel);
    }

    [Fact]
    public void AssistantEngine_ToolsLibrary_EvaluatesToolMetadataAndWinPeQuestions()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ToolsLibrary",
            ItemType = "LibraryTool",
            Title = "CrystalDiskInfo",
            Subtitle = "Storage · Check SMART disk health",
            Metadata = new Dictionary<string, string>
            {
                ["Category"] = "Storage",
                ["Description"] = "Check SMART disk health and drive temperatures.",
                ["WinPESupport"] = "full",
                ["RequiresAdmin"] = "Yes",
                ["RequiresNetwork"] = "No",
                ["ExecutionMode"] = "Native"
            }
        });

        var response = engine.Ask("Does CrystalDiskInfo work in WinPE?", provider);
        Assert.Single(response.Cards);
        Assert.Equal("Tools Library Advisor", response.Cards[0].SourceReference);
        Assert.StartsWith("Yes —", response.Cards[0].Summary);
        Assert.Contains(response.Cards[0].Evidence, e => e.Contains("Requires Admin: Yes", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AssistantEngine_TempFileCleaner_EvaluatesCheckedLocationsAndDataLossQuestions()
    {
        var engine = new AssistantEngine();
        var vm = new ToolkitGUI.ViewModels.TempFileCleanerViewModel();

        foreach (var prompt in vm.QuickPrompts)
        {
            var r = engine.Ask(prompt, vm);
            Assert.NotEmpty(r.Cards);
            Assert.All(r.Cards, c => Assert.Equal("Temp File Cleaner Advisor", c.SourceReference));
        }

        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "TempFileCleaner",
            ItemType = "TempLocation",
            Title = "User Temp (C:)",
            Metadata = new Dictionary<string, string>
            {
                ["Category"] = "User Temp",
                ["Path"] = @"C:\Users\Test\AppData\Local\Temp",
                ["FileCount"] = "120",
                ["Size"] = "45 MB",
                ["IsProtected"] = "No"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "TempFileCleaner",
            ItemType = "TempLocation",
            Title = "Downloads (C:)",
            Metadata = new Dictionary<string, string>
            {
                ["Category"] = "Downloads",
                ["Path"] = @"C:\Users\Test\Downloads",
                ["FileCount"] = "12",
                ["Size"] = "1.2 GB",
                ["IsProtected"] = "No"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "TempFileCleaner",
            ItemType = "TempLocation",
            Title = "Windows Installer (C:)",
            Metadata = new Dictionary<string, string>
            {
                ["Category"] = "Windows Installer",
                ["Path"] = @"C:\Windows\Installer",
                ["FileCount"] = "50",
                ["Size"] = "800 MB",
                ["IsProtected"] = "Yes",
                ["ProtectionReason"] = "Required for uninstall/repair"
            }
        });

        var checkedReply = engine.Ask("Will cleaning delete personal files or logins?", provider);
        Assert.Equal(3, checkedReply.Cards.Count);
        Assert.Equal(AssistantVerdict.SafeToDisable, checkedReply.Cards[0].Verdict);
        Assert.StartsWith("No —", checkedReply.Cards[0].Summary);
        Assert.Equal(AssistantVerdict.Caution, checkedReply.Cards[1].Verdict);
        Assert.Equal(AssistantVerdict.Essential, checkedReply.Cards[2].Verdict);
    }

    [Fact]
    public void AssistantEngine_ChuResults_ScansFailuresAndAllPassedCleanly()
    {
        var engine = new AssistantEngine();
        var vm = new ToolkitGUI.ViewModels.ChuResultsViewModel();

        foreach (var prompt in vm.QuickPrompts)
        {
            var r = engine.Ask(prompt, vm);
            Assert.NotEmpty(r.Cards);
            Assert.All(r.Cards, c => Assert.Equal("CHU Results Advisor", c.SourceReference));
        }

        // Inject a passing entry -> "Are there any hardware failures or warnings?" returns All Passed
        vm.Entries.Clear();
        vm.Entries.Add(new ToolkitGUI.ViewModels.ChuTestEntryViewModel(
            new ToolkitGUI.Services.ChuCorrelatedEntry
            {
                Entry = new ToolkitGUI.Models.ChuTestEntry
                {
                    Category = "CPU",
                    DisplayName = "MMX Test",
                    Status = "PASS",
                    Errors = 0
                },
                CatalogDisplayName = "MMX Test"
            }));

        var passReply = engine.Ask("Are there any hardware failures or warnings?", vm);
        Assert.Single(passReply.Cards);
        Assert.Equal("All Passed", passReply.Cards[0].VerdictLabel);

        // Inject a failing Memory entry -> surfaces FAIL card recommending backup + replacement
        vm.Entries.Add(new ToolkitGUI.ViewModels.ChuTestEntryViewModel(
            new ToolkitGUI.Services.ChuCorrelatedEntry
            {
                Entry = new ToolkitGUI.Models.ChuTestEntry
                {
                    Category = "Memory",
                    DisplayName = "Moving Inversion Test",
                    Status = "FAIL",
                    Errors = 4,
                    Details = "Bit mismatch at 0x1A4000"
                },
                CatalogDisplayName = "Moving Inversion Test",
                ShowDiagRepairLink = true,
                HighlightContext = "Memory"
            }));

        var failReply = engine.Ask("Should I be worried about these results?", vm);
        Assert.Single(failReply.Cards);
        Assert.Equal(AssistantVerdict.Suspicious, failReply.Cards[0].Verdict);
        Assert.StartsWith("Yes —", failReply.Cards[0].Summary);
        Assert.Contains("backup", failReply.Cards[0].Recommendation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_StorageRecovery_AllQuickPromptsAndCriticalFindingsWork()
    {
        var engine = new AssistantEngine();
        var vm = new ToolkitGUI.ViewModels.StorageRecoveryViewModel();

        foreach (var prompt in vm.QuickPrompts)
        {
            var r = engine.Ask(prompt, vm);
            Assert.NotEmpty(r.Cards);
            Assert.All(r.Cards, c => Assert.Equal("Storage Recovery Advisor", c.SourceReference));
        }

        var safetyReply = engine.Ask("Will inspecting or repairing erase my data?", vm);
        Assert.Contains("read-only", safetyReply.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("snapshot", safetyReply.Cards[0].Recommendation, StringComparison.OrdinalIgnoreCase);

        vm.Findings.Add(new ToolkitGUI.Models.StorageFindingRowViewModel
        {
            FindingId = "GPT-01",
            Category = "GPT",
            Title = "Damaged Primary GPT Header",
            Status = "Damaged",
            Severity = "Critical",
            EvidenceSummary = "Primary GPT signature invalid at LBA 1; Backup GPT intact.",
            Recommendation = "Restore Primary GPT from Backup GPT."
        });

        var critReply = engine.Ask("Are there any critical disk findings?", vm);
        Assert.Single(critReply.Cards);
        Assert.Equal(AssistantVerdict.Suspicious, critReply.Cards[0].Verdict);
        Assert.Contains("Raw Metadata Snapshot", critReply.Cards[0].Recommendation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_FileManager_ProtectsOsPathsAndFlagsSuspiciousTempExecutables()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "kernel32.dll",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"C:\Windows\System32\kernel32.dll",
                ["IsDirectory"] = "No",
                ["Extension"] = ".dll"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "bootmgr",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"C:\bootmgr",
                ["IsDirectory"] = "No"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "debug.log",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"C:\Users\Test\AppData\Local\Temp\debug.log",
                ["IsDirectory"] = "No",
                ["Extension"] = ".log"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "dropper.ps1",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"C:\Users\Test\AppData\Local\Temp\dropper.ps1",
                ["IsDirectory"] = "No",
                ["Extension"] = ".ps1"
            }
        });

        var response = engine.Ask("Are checked files safe to delete?", provider);
        Assert.Equal(4, response.Cards.Count);
        Assert.Equal(AssistantVerdict.Essential, response.Cards[0].Verdict);
        Assert.Equal("Do Not Delete", response.Cards[0].VerdictLabel);
        Assert.Equal(AssistantVerdict.Essential, response.Cards[1].Verdict);
        Assert.Equal(AssistantVerdict.SafeToDisable, response.Cards[2].Verdict);
        Assert.Equal("Safe to Delete", response.Cards[2].VerdictLabel);
        Assert.Equal(AssistantVerdict.Suspicious, response.Cards[3].Verdict);
        Assert.Equal("Review / Suspicious", response.Cards[3].VerdictLabel);

        provider.CheckedItems.Clear();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "$RECYCLE.BIN",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"F:\$RECYCLE.BIN",
                ["IsDirectory"] = "Yes"
            }
        });
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "System Volume Information",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"F:\System Volume Information",
                ["IsDirectory"] = "Yes"
            }
        });

        var specialReply = engine.Ask("Are checked folders safe to delete?", provider);
        Assert.Equal(2, specialReply.Cards.Count);
        Assert.Equal(AssistantVerdict.Caution, specialReply.Cards[0].Verdict);
        Assert.Contains(specialReply.Cards[0].Evidence, e => e.Contains(@"F:\$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(AssistantVerdict.Essential, specialReply.Cards[1].Verdict);
        Assert.Equal("Do Not Delete", specialReply.Cards[1].VerdictLabel);

        provider.CheckedItems.Clear();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "FileItem",
            Title = "00e256a1-359e-404f-bcff-4ab3eb2a8161",
            Metadata = new Dictionary<string, string>
            {
                ["Path"] = @"C:\Users\Test\AppData\Local\Temp\00e256a1-359e-404f-bcff-4ab3eb2a8161",
                ["IsDirectory"] = "Yes",
                ["Size"] = "0 B"
            }
        });

        var tempDirReply = engine.Ask("Are checked folders safe to delete?", provider);
        Assert.Single(tempDirReply.Cards);
        Assert.Equal(AssistantVerdict.SafeToDisable, tempDirReply.Cards[0].Verdict);
        Assert.Equal("Safe to Delete", tempDirReply.Cards[0].VerdictLabel);
    }

    [Fact]
    public void RecycleBinMetadataHelper_ParsesWindows10AndLegacyIndexFiles()
    {
        Assert.True(ToolkitGUI.Services.RecycleBinMetadataHelper.IsRecycleBinUserFolder(@"D:\$RECYCLE.BIN\S-1-5-21-123-1001"));
        Assert.False(ToolkitGUI.Services.RecycleBinMetadataHelper.IsRecycleBinUserFolder(@"D:\Documents"));

        // Version 2 (Windows 10/11): 8-byte version(2) + 8-byte size + 8-byte filetime + 4-byte charCount + UTF-16LE path
        string v2Path = @"D:\Projects\notes.txt";
        byte[] v2PathBytes = System.Text.Encoding.Unicode.GetBytes(v2Path + "\0");
        byte[] v2 = new byte[28 + v2PathBytes.Length];
        BitConverter.GetBytes(2L).CopyTo(v2, 0);
        BitConverter.GetBytes(2048L).CopyTo(v2, 8);
        BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(v2, 16);
        BitConverter.GetBytes(v2Path.Length + 1).CopyTo(v2, 24);
        v2PathBytes.CopyTo(v2, 28);

        Assert.True(ToolkitGUI.Services.RecycleBinMetadataHelper.TryParseIndexBytes(v2, out var meta2));
        Assert.NotNull(meta2);
        Assert.Equal("notes.txt", meta2!.OriginalName);
        Assert.Equal(@"D:\Projects", meta2.OriginalDirectory);
        Assert.Equal(2048L, meta2.OriginalSize);

        // Version 1 (Vista/7/8): 8-byte version(1) + 8-byte size + 8-byte filetime + UTF-16LE path
        string v1Path = @"C:\Temp\old.log";
        byte[] v1PathBytes = System.Text.Encoding.Unicode.GetBytes(v1Path + "\0");
        byte[] v1 = new byte[24 + v1PathBytes.Length];
        BitConverter.GetBytes(1L).CopyTo(v1, 0);
        BitConverter.GetBytes(512L).CopyTo(v1, 8);
        BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(v1, 16);
        v1PathBytes.CopyTo(v1, 24);

        Assert.True(ToolkitGUI.Services.RecycleBinMetadataHelper.TryParseIndexBytes(v1, out var meta1));
        Assert.NotNull(meta1);
        Assert.Equal("old.log", meta1!.OriginalName);
        Assert.Equal(@"C:\Temp", meta1.OriginalDirectory);
    }

    [Fact]
    public void KnowledgeBaseService_TechnicianFaq_AnswersRealWorldFollowUpQuestions()
    {
        var kb = new KnowledgeBaseService();

        var lsp = kb.Search("what happens when third-party VPN/proxy/firewall LSP hooks are removed?", "FastFixes");
        Assert.NotEmpty(lsp);
        Assert.Contains("Winsock", lsp[0].Title + " " + lsp[0].Summary, StringComparison.OrdinalIgnoreCase);

        var recycle = kb.Search("why are files in $RECYCLE.BIN named $I and $R?", "FileManager");
        Assert.NotEmpty(recycle);
        Assert.Contains("$I", recycle[0].Summary, StringComparison.OrdinalIgnoreCase);

        var guid = kb.Search("why are there empty 0 B GUID folders in Temp?", "FileManager");
        Assert.NotEmpty(guid);
        Assert.Contains("GUID", guid[0].Title + " " + guid[0].Summary, StringComparison.OrdinalIgnoreCase);

        var chuVsDiag = kb.Search("what is the difference between CHU Pre-Boot and Windows Diag & Repair?", "DiagAndRepair");
        Assert.NotEmpty(chuVsDiag);
        Assert.Contains("CHU", chuVsDiag[0].Title, StringComparison.OrdinalIgnoreCase);

        var quarantine = kb.Search("how do I restore a file from CST Quarantine?", "MalwareCleanup");
        Assert.NotEmpty(quarantine);
        Assert.Contains("Quarantine", quarantine[0].Title + " " + quarantine[0].Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StartupEntryAdvisor_OneDriveRunOnceCleanup_IsNotFlaggedAsSuspicious()
    {
        var advisor = new StartupEntryAdvisor();
        var entry = new ToolkitGUI.Models.StartupEntry
        {
            Name = "Delete Cached Update Binary",
            FilePath = @"C:\WINDOWS\system32\cmd.exe /q /c del /q ""C:\Program Files\Microsoft OneDrive\Update\OneDriveSetup.exe""",
            SourceGroup = @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
            Publisher = "Microsoft Corporation",
            IsSigned = true,
            SignedBy = "Microsoft Corporation",
            IsHijackSuspicious = true,
            HasAnalysisWarning = false,
            IsDeviated = false
        };

        var card = advisor.EvaluateStartupEntry(entry);
        Assert.Equal(AssistantVerdict.SafeToDisable, card.Verdict);
        Assert.Contains("OneDrive", card.Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_WholeListRiskScan_RanksSuspiciousAheadOfEarlierCautionItems()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        for (int i = 1; i <= 7; i++)
        {
            provider.LiveItems.Add(new AssistantContextItem
            {
                ToolId = "ProcessAnalyzer",
                ItemType = "Process",
                Title = $"ProtectedSvc{i}.exe (PID {1000 + i})",
                Metadata = new Dictionary<string, string>
                {
                    ["Name"] = $"ProtectedSvc{i}.exe",
                    ["RiskBand"] = "Caution"
                }
            });
        }

        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "bad_helper1.exe (PID 9001)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "bad_helper1.exe",
                ["Path"] = @"C:\Users\Tech\AppData\Local\Temp\bad_helper1.exe",
                ["Signed"] = "No",
                ["RiskBand"] = "Warning"
            }
        });

        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "bad_helper2.exe (PID 9002)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "bad_helper2.exe",
                ["Path"] = @"C:\ProgramData\bad_helper2.exe",
                ["Signed"] = "No",
                ["RiskBand"] = "Warning"
            }
        });

        var response = engine.Ask("Are there any suspicious or warning items?", provider);

        Assert.Equal(6, response.Cards.Count);
        Assert.Equal(AssistantVerdict.Suspicious, response.Cards[0].Verdict);
        Assert.Equal(AssistantVerdict.Suspicious, response.Cards[1].Verdict);
        Assert.Contains("2 suspicious", response.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("7 caution", response.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_WholeListSafeToStopScan_PrioritizesHighResourceProcesses()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "notepad.exe (PID 2001)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "notepad.exe",
                ["Path"] = @"C:\Program Files\Notepad\notepad.exe",
                ["Signed"] = "Yes",
                ["Cpu"] = "0.2%",
                ["Memory"] = "18 MB"
            }
        });

        provider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "heavy_app.exe (PID 2002)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "heavy_app.exe",
                ["Path"] = @"C:\Program Files\HeavyApp\heavy_app.exe",
                ["Signed"] = "Yes",
                ["Cpu"] = "28.5%",
                ["Memory"] = "1.4 GB",
                ["InStartup"] = "Yes"
            }
        });

        var response = engine.Ask("Is there anything safe to stop?", provider);

        Assert.Equal(2, response.Cards.Count);
        Assert.StartsWith("heavy_app.exe", response.Cards[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Got BSOD 0x0000007B on startup", "INACCESSIBLE_BOOT_DEVICE")]
    [InlineData("Stop code 0x7B after cloning", "INACCESSIBLE_BOOT_DEVICE")]
    [InlineData("Getting CRITICAL_PROCESS_DIED on boot", "CRITICAL_PROCESS_DIED")]
    [InlineData("DISM failed with 0x800f081f", "0x800F081F")]
    [InlineData("What does Event ID 41 mean?", "Event ID 41")]
    [InlineData("Robocopy returned exit code 8", "Robocopy Exit Code 8")]
    public void AssistantEngine_ErrorCodeDecoder_DecodesBsodDismEventAndToolCodes(string query, string expectedTitleFragment)
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        var response = engine.Ask(query, provider);

        Assert.NotEmpty(response.Cards);
        Assert.Contains(expectedTitleFragment, response.Cards[0].Title, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CDE Error Decoder", response.Cards[0].SourceReference, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KnowledgeBaseService_SupportsTypoToleranceAndStemming()
    {
        var kb = new KnowledgeBaseService();

        var typoResults = kb.Search("quaratine restore");
        Assert.NotEmpty(typoResults);
        Assert.Contains("Quarantine", typoResults[0].Title + " " + typoResults[0].Summary, StringComparison.OrdinalIgnoreCase);

        var stemResults = kb.Search("quarantining files");
        Assert.NotEmpty(stemResults);
        Assert.Contains("Quarantine", stemResults[0].Title + " " + stemResults[0].Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KnowledgeBaseService_ExtractsQueryAwareSnippetFromLongSection()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "CdeKbTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var intro = string.Join(" ", System.Linq.Enumerable.Repeat(
                "This introductory sentence describes general Windows maintenance procedures and standard diagnostic preparation steps.", 5));
            var md = $"# Sample Maintenance Chapter\n\n## Long Diagnostics Section\n{intro} When you encounter uniqueDiagMarkerXyz during recovery, use Bootloader Repair immediately.\n";
            File.WriteAllText(Path.Combine(tempDir, "01_Test.md"), md);

            var kb = new KnowledgeBaseService(tempDir);
            var results = kb.Search("uniqueDiagMarkerXyz");

            Assert.Single(results);
            Assert.Contains("uniqueDiagMarkerXyz", results[0].Summary, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void AssistantEngine_SessionFollowUp_ResolvesNamedEntryPronoun()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        var first = engine.Ask("Is OneDrive safe to disable?", provider);
        Assert.Single(first.Cards);
        Assert.Equal(AssistantVerdict.SafeToDisable, first.Cards[0].Verdict);

        var followUp = engine.Ask("Will it break anything if I disable it?", provider);
        Assert.StartsWith("Following up on", followUp.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Single(followUp.Cards);
        Assert.Equal(AssistantVerdict.SafeToDisable, followUp.Cards[0].Verdict);
    }

    [Fact]
    public void AssistantEngine_SessionFollowUp_ResolvesPreviouslyCheckedItemAfterUnchecking()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        var entry = new StartupEntry
        {
            Name = "HP ENVY Photo 7100 (NET)",
            Publisher = "HP Inc.",
            IsSigned = true,
            SignedDisplay = "HP Inc.",
            FilePath = @"C:\Program Files\HP\HP ENVY Photo 7100 series\Bin\ScanToPCActivationApp.exe"
        };
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "StartupManager",
            ItemType = nameof(StartupEntry),
            Title = entry.Name,
            SourceObject = entry
        });

        var first = engine.Ask("What is this?", provider);
        Assert.Single(first.Cards);

        provider.CheckedItems.Clear();

        var followUp = engine.Ask("Will the printer stop working if I disable it?", provider);
        Assert.StartsWith("Following up on", followUp.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Single(followUp.Cards);
        Assert.Contains("printing will continue to work", followUp.Cards[0].Summary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_ResetSession_ClearsFollowUpMemory()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        engine.Ask("Is OneDrive safe to disable?", provider);
        engine.ResetSession();

        var afterReset = engine.Ask("Will it break anything?", provider);
        Assert.DoesNotContain("Following up on", afterReset.Text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("PC boots to black screen", "Black Screen")]
    [InlineData("Drive showing RAW partition", "RAW")]
    [InlineData("100% disk usage and freezing", "100% Disk Usage")]
    public void AssistantEngine_SymptomRunbooks_ReturnOrderedWorkflowSteps(string query, string expectedTitleFragment)
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        var response = engine.Ask(query, provider);

        Assert.Single(response.Cards);
        Assert.Equal("WORKFLOW RUNBOOK", response.Cards[0].VerdictLabel);
        Assert.Contains(expectedTitleFragment, response.Cards[0].Title, StringComparison.OrdinalIgnoreCase);
        Assert.True(response.Cards[0].Evidence.Count >= 3);
        Assert.StartsWith("Step 1:", response.Cards[0].Evidence[0], StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantResponseCard_BuildWorkOrderCopyText_FormatsTitleVerdictSummaryEvidenceAndRecommendation()
    {
        var card = new AssistantResponseCard
        {
            Title = "0x0000007B — INACCESSIBLE_BOOT_DEVICE",
            Verdict = AssistantVerdict.Suspicious,
            VerdictLabel = "BSOD STOP CODE",
            Summary = "Windows lost access to the boot partition.",
            Evidence = new List<string> { "Cause: AHCI/RAID mismatch", "Recommended CDE Tool: Bootloader Repair" },
            Recommendation = "Check BIOS storage mode."
        };

        var text = card.BuildWorkOrderCopyText();

        Assert.Contains("0x0000007B — INACCESSIBLE_BOOT_DEVICE [BSOD STOP CODE]", text);
        Assert.Contains("Windows lost access to the boot partition.", text);
        Assert.Contains("• Cause: AHCI/RAID mismatch", text);
        Assert.Contains("Recommendation: Check BIOS storage mode.", text);
    }

    [Fact]
    public void KnowledgeBaseService_FieldFeedbackVsGenerateWorkOrder_RanksWorkOrdersFaqFirst()
    {
        var kb = new KnowledgeBaseService();

        var results = kb.Search("what is the difference between Export Field Feedback Zip and Generate Work Order?");

        Assert.NotEmpty(results);
        Assert.Contains("Export Field Feedback Zip", results[0].Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Temp File Cleaner", results[0].Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("WinPE", results[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void KnowledgeBaseService_ExportFieldFeedbackZip_RanksFieldFeedbackFirst()
    {
        var kb = new KnowledgeBaseService();

        var results = kb.Search("what does Export Field Feedback Zip do?");

        Assert.NotEmpty(results);
        Assert.Contains("Export Field Feedback Zip", results[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("what is the difference between Temp File Cleaner and Post-Op Cleanup?", "Temp File Cleaner vs. Post-Op Cleanup")]
    [InlineData("Fast Fixes vs OS Repair", "Fast Fixes vs. OS Repair")]
    [InlineData("Robocopy Copy vs Mirror", "Robocopy Copy vs. Mirror")]
    public void KnowledgeBaseService_ComparisonQueries_StillRankExpectedFaqFirst(string query, string expectedTitleFragment)
    {
        var kb = new KnowledgeBaseService();

        var results = kb.Search(query);

        Assert.NotEmpty(results);
        Assert.Contains(expectedTitleFragment, results[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void WordPieceTokenizer_WrapsClsAndSepTokens()
    {
        var vocabPath = Path.Combine(AppContext.BaseDirectory, "Data", "Assistant", "Embeddings", "vocab.txt");
        if (!File.Exists(vocabPath))
            return;

        var tokenizer = new WordPieceTokenizer(vocabPath);
        var (inputIds, attentionMask, tokenTypeIds) = tokenizer.Encode("Export Field Feedback Zip");

        Assert.True(inputIds.Length >= 6);
        Assert.Equal(101L, inputIds[0]); // [CLS]
        Assert.Equal(102L, inputIds[^1]); // [SEP]
        Assert.All(attentionMask, m => Assert.Equal(1L, m));
        Assert.All(tokenTypeIds, t => Assert.Equal(0L, t));
    }

    [Fact]
    public void LocalEmbeddingService_MissingModel_DegradesGracefully()
    {
        using var embedder = new LocalEmbeddingService("nonexistent_model.onnx", "nonexistent_vocab.txt");

        Assert.False(embedder.IsAvailable);
        Assert.Null(embedder.Embed("test query", isQuery: true));
    }

    [Fact]
    public void LocalEmbeddingService_SemanticSimilarity_PrefersFieldFeedbackOverNvme()
    {
        using var embedder = new LocalEmbeddingService();
        if (!embedder.IsAvailable)
            return;

        var qVec = embedder.Embed("what is Export Field Feedback Zip used for?", isQuery: true);
        var feedbackVec = embedder.Embed(
            "Technician FAQ — Work Orders: Generate Work Order vs. Export Field Feedback Zip: what is the difference? Export Field Feedback Zip bundles an existing case's diagnostic artifacts, timeline, scrubbed work order JSON, and logs into a local .zip for field support.",
            isQuery: false);
        var nvmeVec = embedder.Embed(
            "Technician FAQ — S.M.A.R.T.: NVMe Percentage Used, Available Spare, and Media Errors explained. NVMe Percentage Used estimates flash endurance consumed vs. the manufacturer's rated lifespan.",
            isQuery: false);

        Assert.NotNull(qVec);
        Assert.NotNull(feedbackVec);
        Assert.NotNull(nvmeVec);

        double simFeedback = LocalEmbeddingService.CosineSimilarity(qVec!, feedbackVec!);
        double simNvme = LocalEmbeddingService.CosineSimilarity(qVec!, nvmeVec!);

        Assert.True(simFeedback > simNvme + 0.10, $"Expected Field Feedback similarity ({simFeedback:F3}) >> NVMe ({simNvme:F3})");
    }

    [Fact]
    public void KnowledgeBaseService_FieldFeedbackUsedFor_RanksFieldFeedbackFirstAndFiltersNvmeNoise()
    {
        var kb = new KnowledgeBaseService();

        var results = kb.Search("what is Export Field Feedback Zip used for?");

        Assert.NotEmpty(results);
        Assert.Contains("Export Field Feedback Zip", results[0].Title, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(results, r => r.Title.Contains("NVMe Percentage Used", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("msedgewebview2", @"C:\Program Files (x86)\Microsoft\EdgeWebView\Application\158.0.4370.45\msedgewebview2.exe", "uninstall or block")]
    [InlineData("OfficeClickToRun", @"C:\Program Files\Common Files\Microsoft Shared\ClickToRun\OfficeClickToRun.exe", "Office")]
    [InlineData("TiWorker", @"C:\Windows\WinSxS\amd64_microsoft-windows-servicingstack\TiWorker.exe", "Windows Update")]
    [InlineData("dotnet", @"C:\Program Files\dotnet\dotnet.exe", "Command line")]
    public void ToolItemAdvisor_SystemAdjacentProcessesWithoutDeepScan_ReturnCautionWithGuidance(
        string processName,
        string path,
        string expectedRecommendationFragment)
    {
        var advisor = new ToolItemAdvisor();
        var item = new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = $"{processName} (PID 1234)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = processName,
                ["Path"] = path,
                ["Publisher"] = "Microsoft Corporation",
                ["Signed"] = "—"
            }
        };

        var card = advisor.EvaluateProcess(item, "Are checked processes safe to terminate?");

        Assert.Equal(AssistantVerdict.Caution, card.Verdict);
        Assert.Equal("CAUTION", card.VerdictLabel);
        Assert.Contains(expectedRecommendationFragment, card.Recommendation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_GeneralHowToQuestion_DoesNotGetHijackedByLiveItemSubstring()
    {
        var engine = new AssistantEngine();
        var fileManagerProvider = new FakeContextProvider();
        // Use a FileManager-scoped provider for the Temp folder test
        var fmMock = new FileManagerFakeProvider();
        fmMock.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "FileManager",
            ItemType = "Folder",
            Title = "Temp",
            Subtitle = @"D:\Temp"
        });

        var howTo = engine.Ask("How do I spot suspicious files in Temp?", fmMock);
        Assert.DoesNotContain("Found 1 matching entry", howTo.Text, StringComparison.OrdinalIgnoreCase);

        var deleteTemp = engine.Ask("Is Temp safe to delete?", fmMock);
        Assert.Contains("Found 1 matching entry", deleteTemp.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Temp", deleteTemp.Cards[0].Title);

        fileManagerProvider.LiveItems.Add(new AssistantContextItem
        {
            ToolId = "StartupManager",
            ItemType = nameof(StartupEntry),
            Title = "OneDrive",
            SourceObject = new StartupEntry
            {
                Name = "OneDrive",
                Publisher = "Microsoft Corporation",
                IsSigned = true,
                SignedDisplay = "Microsoft Corporation",
                FilePath = @"C:\Users\Tech\AppData\Local\Microsoft\OneDrive\OneDrive.exe"
            }
        });

        var disableOneDrive = engine.Ask("How do I disable OneDrive?", fileManagerProvider);
        Assert.Contains("Found 1 matching entry", disableOneDrive.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("OneDrive", disableOneDrive.Cards[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FileManagerFakeProvider : IAssistantContextProvider
    {
        public string ToolId => "FileManager";
        public string ToolDisplayName => "File Manager";
        public IReadOnlyList<string> QuickPrompts => Array.Empty<string>();
        public List<AssistantContextItem> LiveItems { get; } = new();
        public event EventHandler? ContextChanged { add { } remove { } }
        public IReadOnlyList<AssistantContextItem> GetCheckedItems() => Array.Empty<AssistantContextItem>();
        public IReadOnlyList<AssistantContextItem> GetAllItems() => LiveItems;
        public IReadOnlyList<AssistantContextItem> FindItemsByName(string query)
        {
            var matches = new List<AssistantContextItem>();
            foreach (var item in LiveItems)
            {
                if (!string.IsNullOrWhiteSpace(item.Title) && query.Contains(item.Title, StringComparison.OrdinalIgnoreCase))
                    matches.Add(item);
            }
            return matches;
        }
    }

    [Fact]
    public void ToolItemAdvisor_UnknownProcess_ReturnsCaution_WhileKnownOptionalAppReturnsSafeToEnd()
    {
        var advisor = new ToolItemAdvisor();

        var unknown = new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "CustomVendorAgent (PID 4200)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "CustomVendorAgent",
                ["Path"] = @"C:\Program Files\Vendor\CustomVendorAgent.exe",
                ["Publisher"] = "Vendor Corp",
                ["Signed"] = "—"
            }
        };
        var unknownCard = advisor.EvaluateProcess(unknown, "Is this safe to terminate?");
        Assert.Equal(AssistantVerdict.Caution, unknownCard.Verdict);
        Assert.Equal("CAUTION", unknownCard.VerdictLabel);

        var knownOptional = new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "OneDrive (PID 5100)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "OneDrive",
                ["Path"] = @"C:\Users\Tech\AppData\Local\Microsoft\OneDrive\OneDrive.exe",
                ["Publisher"] = "Microsoft Corporation",
                ["Signed"] = "Yes"
            }
        };
        var knownCard = advisor.EvaluateProcess(knownOptional, "Is this safe to terminate?");
        Assert.Equal(AssistantVerdict.SafeToDisable, knownCard.Verdict);
        Assert.Equal("SAFE TO END", knownCard.VerdictLabel);
    }

    [Fact]
    public void ToolItemAdvisor_UnknownProcessInAppDataWithoutDeepScan_ReturnsCautionWithDeepScanTip()
    {
        var advisor = new ToolItemAdvisor();
        var item = new AssistantContextItem
        {
            ToolId = "ProcessAnalyzer",
            ItemType = "Process",
            Title = "MysteryHelper (PID 7777)",
            Metadata = new Dictionary<string, string>
            {
                ["Name"] = "MysteryHelper",
                ["Path"] = @"C:\Users\Tech\AppData\Local\Mystery\MysteryHelper.exe",
                ["Signed"] = "—"
            }
        };

        var card = advisor.EvaluateProcess(item);
        Assert.Equal(AssistantVerdict.Caution, card.Verdict);
        Assert.Contains("Deep scan", card.Recommendation, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("CST", card.Recommendation, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_LargeCheckedSelection_CapsAndPrioritizesCards()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        for (int i = 0; i < 15; i++)
        {
            var entry = new StartupEntry
            {
                Name = $"App{i}",
                IsSigned = true,
                SignedDisplay = "Vendor",
                FilePath = $@"C:\Program Files\App{i}\app{i}.exe"
            };
            provider.CheckedItems.Add(new AssistantContextItem
            {
                ToolId = "StartupManager",
                ItemType = nameof(StartupEntry),
                Title = entry.Name,
                SourceObject = entry
            });
        }

        var response = engine.Ask("Are checked items safe to disable?", provider);

        Assert.Equal(8, response.Cards.Count);
        Assert.Contains("Analyzed 15 checked items", response.Text);
        Assert.Contains("showing top 8", response.Text);
    }

    [Fact]
    public void AssistantEngine_CheckedItems_DoNotInterceptGeneralFeatureQuestions()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();
        provider.CheckedItems.Add(new AssistantContextItem
        {
            ToolId = "StartupManager",
            ItemType = nameof(StartupEntry),
            Title = "OneDrive",
            SourceObject = new StartupEntry { Name = "OneDrive", FilePath = @"C:\OneDrive\OneDrive.exe" }
        });

        var response = engine.Ask("What is Export Field Feedback Zip used for?", provider);

        Assert.DoesNotContain("Analyzed 1 checked item", response.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Export Field Feedback Zip", response.Cards[0].Title, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void AssistantEngine_FollowUpMemory_DoesNotHijackStandaloneWhyQuestion()
    {
        var engine = new AssistantEngine();
        var provider = new FakeContextProvider();

        engine.Ask("Is OneDrive safe to disable?", provider);

        var newQuestion = engine.Ask("Why does Restart Explorer close open File Explorer windows?", provider);
        Assert.DoesNotContain("Following up on", newQuestion.Text, StringComparison.OrdinalIgnoreCase);

        engine.Ask("Is OneDrive safe to disable?", provider);
        var actualFollowUp = engine.Ask("Will it break anything?", provider);
        Assert.StartsWith("Following up on", actualFollowUp.Text, StringComparison.OrdinalIgnoreCase);
    }
}
