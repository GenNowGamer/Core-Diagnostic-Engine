using System;
using System.Collections.Generic;
using System.IO;
using ToolkitGUI.Models;
using ToolkitGUI.Services.Assistant;
using Xunit;

namespace ToolkitGUI.Tests;

public class CloudAiTests
{
    [Fact]
    public void PiiScrubber_RedactsUserProfilePathEmailAndIp_PreservesSystemPaths()
    {
        var input = @"Checked C:\Users\JohnDoe\AppData\Local\Temp\bad.exe on DESKTOP-CLIENT1 for john.doe@example.com from 192.168.1.45; C:\Windows\System32\svchost.exe and 127.0.0.1 and C:\Users\Public\Desktop";

        var scrubbed = CloudAiPiiScrubber.Scrub(input, userNameOverride: "JohnDoe", machineNameOverride: "DESKTOP-CLIENT1");

        Assert.DoesNotContain("JohnDoe", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("john.doe@example.com", scrubbed, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("192.168.1.45", scrubbed);
        Assert.DoesNotContain("DESKTOP-CLIENT1", scrubbed, StringComparison.OrdinalIgnoreCase);

        Assert.Contains(@"C:\Users\<USER>\AppData\Local\Temp\bad.exe", scrubbed);
        Assert.Contains("<EMAIL>", scrubbed);
        Assert.Contains("<IP>", scrubbed);
        Assert.Contains("<HOST>", scrubbed);
        Assert.Contains(@"C:\Windows\System32\svchost.exe", scrubbed);
        Assert.Contains("127.0.0.1", scrubbed);
        Assert.Contains(@"C:\Users\Public\Desktop", scrubbed);
    }

    [Fact]
    public void CloudAiConfigService_DefaultsAndRoundTripSaveLoad()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"cde_cloud_test_{Guid.NewGuid():N}.json");
        try
        {
            var missing = CloudAiConfigService.Load(tempPath);
            Assert.False(missing.Enabled);
            Assert.False(missing.IsConfigured);
            Assert.Equal(CloudAiConfigService.DefaultModel, missing.Model);

            var saved = new CloudAiConfig
            {
                Enabled = true,
                Provider = "Gemini",
                Model = "gemini-2.5-flash-lite",
                ApiKey = "  test-key-123  "
            };
            Assert.True(CloudAiConfigService.Save(saved, tempPath));

            var loaded = CloudAiConfigService.Load(tempPath);
            Assert.True(loaded.Enabled);
            Assert.True(loaded.IsConfigured);
            Assert.Equal("gemini-2.5-flash-lite", loaded.Model);
            Assert.Equal("test-key-123", loaded.ApiKey);
        }
        finally
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
        }
    }

    [Fact]
    public void SessionWorkflowSummaryStore_CapturesFlaggedStepsAndCapsLength()
    {
        SessionWorkflowSummaryStore.Clear();
        try
        {
            SessionWorkflowSummaryStore.Record(new WorkflowExecutionReport
            {
                WorkflowName = "System Health Check",
                OverallHealth = "Warning",
                Steps = new List<WorkflowExecutionStep>
                {
                    new() { Name = "Reliability Monitor", Status = "Pass", Detail = "OK" },
                    new() { Name = "Critical Events (7 days)", Status = "Warn", Detail = "EventLog 6008 + Kernel-Power 41" }
                }
            });

            var summary = SessionWorkflowSummaryStore.BuildCompactSummary(maxChars: 1500);
            Assert.Contains("System Health Check (Warning, 2 steps)", summary);
            Assert.Contains("Critical Events (7 days) [Warn]: EventLog 6008 + Kernel-Power 41", summary);
            Assert.DoesNotContain("Reliability Monitor", summary);

            var capped = SessionWorkflowSummaryStore.BuildCompactSummary(maxChars: 55);
            Assert.True(capped.Length <= 55);
        }
        finally
        {
            SessionWorkflowSummaryStore.Clear();
        }
    }
}
