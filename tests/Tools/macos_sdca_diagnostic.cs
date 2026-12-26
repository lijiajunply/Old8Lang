// Compile against the installed NETStandard.Library.Ref 2.1 pack and the existing xUnit core.
// The original net10 Release test assembly is loaded at runtime, never rebuilt or replaced.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Old8Lang.SdcaDiagnostic;

public sealed class OriginalSdcaCase
{
    private static void Require(bool value, string reason)
    {
        if (!value) throw new InvalidOperationException(reason);
    }

    private static object Property(object instance, string name) =>
        (instance.GetType().GetProperty(name) ?? throw new MissingMemberException(name)).GetValue(instance);

    private static string Hash(byte[] bytes)
    {
        using (var sha = SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
    }

    [Fact]
    public void OriginalSdcaBoundary()
    {
        const string caseId = "API-MOD-272-boundary";
        const string sourceSha = "734182ed5d54571d5a416958ff2f9071409865065db774f61fbac95568e5dc54";
        var assemblyPath = Path.Combine(AppContext.BaseDirectory, "Old8Lang.Tests.Conformance.dll");
        var assembly = Assembly.LoadFrom(assemblyPath);
        var type = assembly.GetType("Old8Lang.Tests.Conformance.Api.ApiModuleGapContractTests", throwOnError: true);
        var factory = type.GetMethod("CaseData") ?? throw new MissingMethodException("CaseData");
        var row = ((IEnumerable<object[]>)factory.Invoke(null, null)).Single(r => (string)r[0] == caseId);
        var definition = row[1];
        var actualSourceSha = Hash(Encoding.UTF8.GetBytes((string)Property(definition, "SourceCode")));
        Require((string)Property(definition, "CaseId") == caseId, "case identity changed");
        Require(actualSourceSha == sourceSha, "original source changed");
        Require((TimeSpan)Property(definition, "Timeout") == TimeSpan.FromSeconds(60), "timeout changed");
        Require((bool)Property(definition, "IsContract") && (bool)Property(definition, "IncludeVmRoundTrip"), "contract/roundtrip changed");
        Require(Property(definition, "Policy").ToString() == "FullRegression", "policy changed");
        Require(Property(definition, "IsolationLevel").ToString() == "SequentialConsole", "isolation changed");
        var targetModes = definition.GetType().GetMethod("GetTargetModes") ?? throw new MissingMethodException("GetTargetModes");
        var modes = ((IEnumerable)targetModes.Invoke(definition, null)).Cast<object>().Select(v => v.ToString()).ToArray();
        Require(modes.SequenceEqual(new[] { "Interpreter", "Il", "Vm", "VmRoundTrip" }), "target modes changed");
        Require((string)Property(Property(definition, "CommonExpectation"), "ExpectedStdout") == "MlModelHandle\ntrue\n", "oracle changed");
        foreach (var member in new[] { "ModeOverrides", "EnvironmentDependencies", "DefectsByMode", "AwaitingByMode" })
            Require(!((IEnumerable)Property(definition, member)).Cast<object>().Any(), "unexpected override/waiver: " + member);
        foreach (var member in new[] { "KnownDefectLink", "OpenQuestion", "RoundTripExemption" })
            Require(Property(definition, member) == null, "unexpected waiver: " + member);

        var metadataPath = Environment.GetEnvironmentVariable("O8_SDCA_METADATA");
        Require(!string.IsNullOrEmpty(metadataPath), "metadata location absent");
        // Values are constants, verified hexadecimal hashes, and runtime numeric/version values.
        var assemblySha = Hash(File.ReadAllBytes(assembly.Location));
        File.WriteAllText(metadataPath,
            "{\"caseId\":\"" + caseId + "\",\"sourceSha256\":\"" + actualSourceSha +
            "\",\"timeoutMs\":60000,\"policy\":\"FullRegression\",\"modes\":[\"Interpreter\",\"Il\",\"Vm\",\"VmRoundTrip\"]," +
            "\"expectedStdout\":\"MlModelHandle\\ntrue\\n\",\"assemblySha256\":\"" + assemblySha +
            "\",\"logicalProcessorCount\":" + Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture) +
            ",\"runtime\":\"" + Environment.Version.ToString() + "\"}");
        // Invoke the exact original registered method; the genuine xUnit adapter records a real TRX.
        var method = type.GetMethod("ModuleApi_BehavesAsDocumented") ?? throw new MissingMethodException("ModuleApi_BehavesAsDocumented");
        try
        {
            method.Invoke(Activator.CreateInstance(type), row);
        }
        catch (TargetInvocationException ex) when (ex.InnerException != null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }
}
