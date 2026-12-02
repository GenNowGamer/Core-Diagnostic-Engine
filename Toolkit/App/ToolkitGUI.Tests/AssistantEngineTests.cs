using System;
using System.Collections.Generic;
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
}
