#!/usr/bin/env python3
"""P3 收口：把 api-catalog.json 的 786 个入口映射到 Conformance/Api 下的用例或声明 Fact。

用法（仓库根目录）：python3 changes/2026-12-08-测试体系重构方案/update-api-catalog.py
"""
import collections
import glob
import json
import re
import sys

CATALOG = "Old8Lang.Tests/Conformance/Catalog/api-catalog.json"


def collect_case_mapping():
    """扫描 ConformanceCase 块（CommonExpectation 之前），建立 API ID -> CaseId 映射。"""
    mapping = collections.defaultdict(set)
    for path in glob.glob("Old8Lang.Tests/Conformance/Api/*.cs"):
        with open(path, encoding="utf-8") as handle:
            text = handle.read()
        for block in re.split(r"new ConformanceCase", text)[1:]:
            case = re.search(r'CaseId\s*=\s*"([^"]+)"', block)
            if not case:
                continue
            for api_id in re.findall(r'"((?:API)-[A-Z]+-\d+)"', block.split("CommonExpectation")[0]):
                mapping[api_id].add(case.group(1))
    return mapping


# 声明 Fact：没有可执行契约的入口在这里单列，并写明归类原因。
SPECIALIZED = {
    "API-GLB-008": ("ApiGlobalFunctionsConformanceTests.GlobalSpecialApis_AreDeclaredAsSpecialized", "调试入口，输出非稳定契约。"),
    "API-GLB-063": ("ApiGlobalFunctionsConformanceTests.GlobalSpecialApis_AreDeclaredAsSpecialized", "子解释器入口，VM 不执行。"),
    "API-GLB-115": ("ApiGlobalFunctionsConformanceTests.GlobalSpecialApis_AreDeclaredAsSpecialized", "调试变量转储，输出为宿主表示。"),
    "API-CLI-001": ("ApiCliIntegrationConformanceTests.CliEntries_AreDeclaredSpecializedIntegration", "进程级 CLI 参数，见 Docs/CLI_GUIDE.md。"),
    "API-CLI-002": ("ApiCliIntegrationConformanceTests.CliEntries_AreDeclaredSpecializedIntegration", "进程级字节码构建，见 Docs/CLI_GUIDE.md。"),
    "API-CLI-003": ("ApiCliIntegrationConformanceTests.CliEntries_AreDeclaredSpecializedIntegration", "进程级调试/性能工具，见 Docs/DEVELOPER_TOOLS.md。"),
    "API-CLI-004": ("ApiCliIntegrationConformanceTests.CliEntries_AreDeclaredSpecializedIntegration", "进程级项目/包管理，见 Docs/CLI_GUIDE.md。"),
}

ENVIRONMENT_GATED = {
    "API-MOD-289": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "需要外部 MySQL 服务与连接串。"),
    "API-MOD-291": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "需要外部 PostgreSQL 服务与连接串。"),
}

KNOWN_DEFECT = {
    "API-INS-072": ("ApiListInstanceConformanceTests.AggregateAndPredicateSelectors_AreDeclaredKnownDefects", "VM 宿主异常，单列已知缺陷。"),
    "API-INS-073": ("ApiListInstanceConformanceTests.AggregateAndPredicateSelectors_AreDeclaredKnownDefects", "VM 宿主异常，单列已知缺陷。"),
    "API-INS-074": ("ApiListInstanceConformanceTests.AggregateAndPredicateSelectors_AreDeclaredKnownDefects", "VM 宿主异常，单列已知缺陷。"),
    "API-INS-075": ("ApiListInstanceConformanceTests.AggregateAndPredicateSelectors_AreDeclaredKnownDefects", "VM 宿主异常，单列已知缺陷。"),
    "API-INS-133": ("ApiDictionaryInstanceConformanceTests.DictionaryArrayAndTupleConversions_AreDeclaredKnownDefects", "VM 抛 ILangList 断言，语言层无稳定契约。"),
    "API-INS-134": ("ApiDictionaryInstanceConformanceTests.DictionaryArrayAndTupleConversions_AreDeclaredKnownDefects", "解释器/IL 空元组与 VM 异常不一致。"),
    "API-INS-233": ("ApiTupleInstanceConformanceTests.TupleVmSpecificFailures_AreDeclaredKnownDefects", "VM 对存在的元素也返回 -1。"),
    "API-INS-254": ("ApiTupleInstanceConformanceTests.TupleVmSpecificFailures_AreDeclaredKnownDefects", "VM selector Sum 抛 InvalidOperationException。"),
    "API-INS-255": ("ApiTupleInstanceConformanceTests.TupleVmSpecificFailures_AreDeclaredKnownDefects", "VM selector Average 同上。"),
    "API-INS-256": ("ApiTupleInstanceConformanceTests.TupleVmSpecificFailures_AreDeclaredKnownDefects", "VM selector Min 走 Int 取反缺陷路径。"),
    "API-INS-257": ("ApiTupleInstanceConformanceTests.TupleVmSpecificFailures_AreDeclaredKnownDefects", "VM selector Max 与 Min 同一缺陷路径。"),
    "API-INS-260": ("ApiTupleInstanceConformanceTests.TupleVmSpecificFailures_AreDeclaredKnownDefects", "VM ToDict 拒绝元组/列表元素。"),
    "API-MOD-104": ("ApiMathModuleConformanceTests.VectorAdd_IsDeclaredUnexecutableHostCrash", "全部模式对嵌套列表抛宿主 InvalidCastException。"),
    "API-MOD-138": ("ApiCsvModuleConformanceTests.WriteCsvFamilies_AreDeclaredUnexecutableHostCasts", "WriteCsv 家族宿主强转失败，语言层不可捕获。"),
    "API-MOD-139": ("ApiCsvModuleConformanceTests.WriteCsvFamilies_AreDeclaredUnexecutableHostCasts", "WriteCsvFromDictionary 宿主强转失败。"),
    "API-MOD-260": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "训练产物退化为 List<object>，无 ITransformer 可评估。"),
    "API-MOD-261": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "同上，聚类评估链不可达。"),
    "API-MOD-262": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "同上，回归评估链不可达。"),
    "API-MOD-265": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "LoadModel 依赖不可达的 SaveModel 产物。"),
    "API-MOD-266": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "SaveModel 需要合法 ITransformer 实参。"),
    "API-MOD-268": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "标签列期望 Boolean，CSV 加载器提供 Single。"),
    "API-MOD-269": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "训练返回 ITransformer 退化为 List<object>。"),
    "API-MOD-270": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "同上。"),
    "API-MOD-271": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "标签列 schema 不匹配。"),
    "API-MOD-272": ("ApiMachineLearningModuleConformanceTests.TrainAndEvaluateEntries_AreDeclaredKnownDefects", "训练返回 ITransformer 退化为 List<object>。"),
}

UNEXECUTED = {
    "API-MOD-035": ("ApiTerminalModuleConformanceTests.InteractiveAndWindowsOnlyEntries_AreDeclaredUnexecuted", "Windows 专用，非 Windows 平台抛 PlatformNotSupportedException。"),
    "API-MOD-037": ("ApiTerminalModuleConformanceTests.InteractiveAndWindowsOnlyEntries_AreDeclaredUnexecuted", "要求真实交互控制台。"),
    "API-MOD-162": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector2 无 ToArray。"),
    "API-MOD-164": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector2 无静态 Unit。"),
    "API-MOD-178": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector3 无 ToArray。"),
    "API-MOD-180": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector3 无静态 Unit。"),
    "API-MOD-183": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector4 无 Cross。"),
    "API-MOD-194": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector4 无 ToArray。"),
    "API-MOD-196": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，Vector4 无静态 Unit。"),
    "API-MOD-199": ("ApiVectorModuleConformanceTests.VectorPhantomMembers_AreDeclaredCatalogArtifacts", "目录名称并集产物，VectorN 无 Cross。"),
    "API-MOD-274": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "Type 实参无法由语言构造。"),
    "API-MOD-275": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "Type 实参无法由语言构造。"),
    "API-MOD-279": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "Type 实参无法由语言构造。"),
    "API-MOD-280": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "Type 实参无法由语言构造。"),
    "API-MOD-281": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "要求 protoc 生成的 IMessage 类型。"),
    "API-MOD-282": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "要求 protoc 生成的 IMessage 类型。"),
    "API-MOD-283": ("ApiSerializationModuleConformanceTests.ProtobufAndTypeParameterEntries_AreDeclaredUnexecuted", "要求 protoc 生成的 IMessage 类型。"),
    "API-MOD-293": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "entity 需要 CLR 对象，语言侧无法构造。"),
    "API-MOD-298": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "entity 需要 CLR 对象，语言侧无法构造。"),
    "API-MOD-300": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "QueryAll 需要 Type 实参。"),
    "API-MOD-301": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "QueryById 需要 Type 实参。"),
    "API-MOD-304": ("ApiDatabaseModuleConformanceTests.ExternalServerAndOrmEntityEntries_AreDeclaredUnexecuted", "entity 需要 CLR 对象，语言侧无法构造。"),
}

for number in range(214, 260):
    UNEXECUTED[f"API-MOD-{number:03d}"] = (
        "ApiNetModuleConformanceTests.NetEntries_AreDeclaredUnexecuted",
        "网络 I/O / Task / .NET 委托实参，语言侧直接可用性受限。",
    )


def main():
    with open(CATALOG, encoding="utf-8") as handle:
        catalog = json.load(handle)

    case_map = collect_case_mapping()
    declared = {**SPECIALIZED, **ENVIRONMENT_GATED, **KNOWN_DEFECT, **UNEXECUTED}

    for entry in catalog["entries"]:
        api_id = entry["id"]
        entry.pop("statusNote", None)
        if api_id in SPECIALIZED:
            fact, note = SPECIALIZED[api_id]
            entry["status"] = "MappedSpecialized"
            entry["mappedCases"] = [fact]
            entry["statusNote"] = note
        elif api_id in ENVIRONMENT_GATED:
            fact, note = ENVIRONMENT_GATED[api_id]
            entry["status"] = "MappedEnvironmentGated"
            entry["mappedCases"] = [fact]
            entry["statusNote"] = note
        elif api_id in KNOWN_DEFECT:
            fact, note = KNOWN_DEFECT[api_id]
            entry["status"] = "MappedKnownDefect"
            entry["mappedCases"] = [fact]
            entry["statusNote"] = note
        elif api_id in UNEXECUTED:
            fact, note = UNEXECUTED[api_id]
            entry["status"] = "MappedUnexecuted"
            entry["mappedCases"] = [fact]
            entry["statusNote"] = note
        elif api_id in case_map:
            entry["status"] = "Mapped"
            entry["mappedCases"] = sorted(case_map[api_id])
        else:
            entry["status"] = "Pending"
            entry["mappedCases"] = []

    pending = [entry["id"] for entry in catalog["entries"] if entry["status"] == "Pending"]
    if pending:
        print(f"仍有 {len(pending)} 个入口未映射: {pending[:20]}", file=sys.stderr)
        sys.exit(1)

    counts = collections.Counter(entry["status"] for entry in catalog["entries"])
    summary = catalog["summary"]
    summary["mappedEntries"] = len(catalog["entries"])
    summary["totalEntries"] = len(catalog["entries"])
    summary["coverageStatus"] = "P3_Api_Mapped"
    summary["statusCounts"] = dict(sorted(counts.items()))

    with open(CATALOG, "w", encoding="utf-8") as handle:
        json.dump(catalog, handle, ensure_ascii=False, indent=2)
        handle.write("\n")

    print(f"入口总数 {len(catalog['entries'])}，状态分布 {dict(counts)}")


if __name__ == "__main__":
    main()
