#!/usr/bin/env python3
"""P3 收口：把 api-catalog.json 的 786 个入口映射到 Conformance/Api 下的用例或声明 Fact。

用法（仓库根目录）：python3 changes/2026-12-08-测试体系重构方案/update-api-catalog.py
"""
import collections
import glob
import json
import os
import re
import sys

CATALOG = "Old8Lang.Tests/Conformance/Catalog/api-catalog.json"
INVENTORY = "TestResults/conformance-inventory.json"


def collect_case_mapping():
    """从 conformance-inventory.json 建立 API ID -> CaseId 映射（用例可用常量/范围声明 ApiIds）。"""
    mapping = collections.defaultdict(set)
    if os.path.exists(INVENTORY):
        with open(INVENTORY, encoding="utf-8") as handle:
            inventory = json.load(handle)
        for case in inventory.get("cases", []):
            case_id = case.get("caseId")
            if not case_id:
                continue
            for api_id in case.get("apiIds", []):
                if re.fullmatch(r"API-[A-Z]+-\d+", api_id):
                    mapping[api_id].add(case_id)
        if mapping:
            return mapping

    # 回退：直接扫描 ConformanceCase 块（用例 ApiIds 使用字面量时可用）。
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
    "API-INS-092": ("ApiListInstanceConformanceTests.ListToTuple_IsDeclaredEmptyInInterpreterAndIl", "解释器/IL 的 ToTuple 返回空元组，VM 正确；见 changes/Todo.md。"),
    "API-INS-186": ("ApiArrayInstanceConformanceTests.ArrayToTuple_IsDeclaredEmptyInInterpreterAndIl", "解释器/IL 的 ToTuple 返回空元组，VM 正确；与 List 092 同一缺陷，见 changes/Todo.md。"),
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
    "API-MOD-165": ("ApiVectorModuleConformanceTests.VectorModuleContract_PassesThreeModes", "可执行 KnownDefect 用例：IL/VM 不支持模块静态成员访问，保持正确契约并计 KnownFailure。"),
    "API-MOD-181": ("ApiVectorModuleConformanceTests.VectorModuleContract_PassesThreeModes", "同上：Vector3.Zero 仅解释器可用。"),
    "API-MOD-197": ("ApiVectorModuleConformanceTests.VectorModuleContract_PassesThreeModes", "同上：Vector4.Zero 仅解释器可用。"),
    "API-MOD-212": ("ApiVectorModuleConformanceTests.VectorModuleContract_PassesThreeModes", "同上：VectorN.Zero 仅解释器可用。"),
    "API-MOD-213": ("ApiVectorModuleConformanceTests.VectorModuleContract_PassesThreeModes", "同上：VectorN.Unit 仅解释器可用。"),
}

EXCLUDED = {}


def _exclude(ids, dimension, reason):
    for api_id in ids:
        EXCLUDED.setdefault(api_id, {})[dimension] = reason


# 不适用维度的逐项依据；见 scenario-catalog.json 的 excludedDimensions。
_SCALAR_NO_EMPTY = (
    "标量值没有空接收者形态，相关方法无参数；空值/空串语义不适用。")
_exclude([f"API-INS-{n}" for n in range(261, 275)],
         "empty_or_null_negative",
         "字符为单码点值，不存在空/空串接收者；全部方法无参数。" + _SCALAR_NO_EMPTY)
_exclude(["API-INS-284", "API-INS-285", "API-INS-286", "API-INS-288",
          "API-INS-289", "API-INS-290", "API-INS-291"],
         "empty_or_null_negative",
         "标量的转换/比较对任意接收者均有定义（0、负数、跨类型相等均已覆盖边界），方法无参数。" + _SCALAR_NO_EMPTY)
_exclude([f"API-INS-{n}" for n in range(275, 283)],
         "empty_or_null_negative",
         "类型值没有空值形态，方法均无参数；非法实参只存在于 IsAssignableFrom（API-INS-283 缺陷用例）。")
_exclude(["API-LCK-001", "API-LCK-002"],
         "type_error_negative",
         "读取成员不接受参数，不存在类型校验入口（见 API_REFERENCE LockedVariable 表）。")
_exclude(["API-LCK-003"],
         "type_error_negative",
         "Set 向目标绑定写入任意受支持值，动态类型下不产生类型错误（实测 int 锁写入字符串成功）。")
_exclude(["API-LCK-007"],
         "type_error_negative",
         "Add 等价于 Update(x => x + delta)，合法拼接/运算不产生类型错误（实测字符串与整数拼接得到 abc1）。")
_exclude([f"API-INS-{n}" for n in range(194, 208)],
         "empty_or_null_negative",
         "Task/TaskCompletionSource/CancellationTokenSource 接收者没有空值或空集合形态；"
         "完成态、重复设置与取消后重设由 boundary 用例覆盖。")
_exclude([f"API-INS-{n}" for n in range(208, 215)],
         "empty_or_null_negative",
         "Thread 接收者没有空值或空集合形态；未启动、已加入、已取消与 Retry(0)/WithTimeout(0) "
         "等生命周期边界由 boundary 用例覆盖。")

# ---- API-GLB（全局函数）维度依据 ----
_GLB_VOID = "无返回值（void），不适用返回值/类型断言。"
_GLB_OPAQUE = "返回不透明资源句柄，值契约由后续操作间接断言。"
_GLB_ASYNC_BOUNDARY = ("异步组合入口的边界依赖 Task/取消令牌构造，无法以稳定 stdout 契约三模式执行；"
                       "空序列路径与 normal 用例同源，本轮未单列。")
_GLB_SPECIALIZED = "调试/子解释器入口，声明为 Specialized，无三模式行为契约。"
_GLB_DISPOSE_BOUNDARY = "释放入口无参数边界；重复释放依赖宿主状态，本轮不纳入三模式契约。"
_GLB_BLOCKING_BOUNDARY = "阻塞调用无超时/参数边界，由 normal 用例覆盖；非阻塞边界见对应 Try* 入口。"
_GLB_ZERO_ARG_BOUNDARY = "零参入口，无参数边界形态。"
_GLB_CONCURRENCY_INVALID = ("非法句柄/非法参数在解释器抛宿主 ArgumentException（不被 try/catch 捕获），"
                            "IL/VM 可捕获；无三模式统一错误契约（实测 MutexTryLock/Cancel/Create*），"
                            "见 changes/Todo.md。")
_GLB_REFLECTION_INVALID = ("非类实例接收者使 IL 生成无效 IL（IL001），解释器/VM 抛属性错误；"
                           "无三模式统一错误契约（实测 GetField/SetField/GetClassInfo/GetTypeInfo/GetMemberInfo），"
                           "见 changes/Todo.md。")
_GLB_INTERACTIVE = "交互输入入口依赖控制台环境，非法实参/边界契约未纳入三模式用例。"

_exclude([f"API-GLB-{n:03d}" for n in [11, 16, 18, 19, 20, 23, 27, 28, 29, 33, 34, 37, 39, 43, 45, 47,
                                       48, 50, 51, 52, 53, 56, 58, 60, 61, 65, 68, 69, 88, 90, 114]],
         "return_value_and_type", _GLB_VOID)
_exclude([f"API-GLB-{n:03d}" for n in [9, 17, 21, 22, 32, 38, 44, 49, 57]],
         "return_value_and_type", _GLB_OPAQUE)
_exclude(["API-GLB-073"], "return_value_and_type",
         "写入文件入口返回 void/未断言，副作用由 ObservedFiles 断言。")
_exclude(["API-GLB-101"], "return_value_and_type",
         "SetField 以语句形式调用，返回值未被断言；效果由 GetField 观测。")
_exclude(["API-GLB-106"], "return_value_and_type",
         "零参 Tuple() 在 IL 返回 null（ILangList 断言），无三模式一致的值断言点，见 changes/Todo.md。")

_exclude([f"API-GLB-{n:03d}" for n in [1, 2, 3, 4, 5]], "boundary", _GLB_ASYNC_BOUNDARY)
_exclude([f"API-GLB-{n:03d}" for n in [8, 63, 115]], "boundary", _GLB_SPECIALIZED)
_exclude([f"API-GLB-{n:03d}" for n in [16, 20, 28, 37, 43, 48, 56, 61]], "boundary",
         _GLB_DISPOSE_BOUNDARY)
_exclude([f"API-GLB-{n:03d}" for n in [23, 25, 27, 39, 45, 50, 52, 58]], "boundary",
         _GLB_BLOCKING_BOUNDARY)
_exclude([f"API-GLB-{n:03d}" for n in [17, 21, 30, 31, 44, 49]], "boundary",
         _GLB_ZERO_ARG_BOUNDARY)
_exclude([f"API-GLB-{n:03d}" for n in [10, 11, 12, 13, 14]], "boundary",
         "原子读取/算术入口无参数边界形态；CAS 竞争与零初始值边界由 009/015 覆盖。")
_exclude(["API-GLB-017"], "boundary",
         "创建入口无参数边界形态；取消/延时取消边界由 018/019 覆盖。")
_exclude(["API-GLB-033"], "boundary",
         "归零后的递减依赖宿主实现（可能抛宿主异常），未建立三模式契约。")
_exclude([f"API-GLB-{n:03d}" for n in [47, 51, 53, 60]], "boundary",
         "释放/解锁在未持有或超量时依赖宿主实现，本轮未建立三模式契约；正常持有路径由 normal 覆盖。")
_exclude([f"API-GLB-{n:03d}" for n in [66, 67]], "boundary", _GLB_INTERACTIVE)
_exclude(["API-GLB-068"], "boundary", "写入 stderr 的调试入口，输出顺序/重定向非稳定契约。")
_exclude(["API-GLB-069"], "boundary", "依赖真实控制台的清屏操作，无非交互稳定契约。")
_exclude(["API-GLB-071"], "boundary",
         "空对象反序列化结果在解释器为无 Count 的 JsonObject（与 IL/VM 不一致），无统一边界契约，"
         "见 changes/Todo.md。")
_exclude([f"API-GLB-{n:03d}" for n in [72, 73]], "boundary",
         "文件读写入口的边界依赖临时文件系统状态，本轮未单列。")
_exclude(["API-GLB-085"], "boundary",
         "空序列 ToList 由 Take/Skip/Where 等边界用例间接执行，本位未单列断言。")
_exclude([f"API-GLB-{n:03d}" for n in [91, 92, 93, 94, 96, 98, 100, 101, 102]], "boundary",
         "反射查询无独立边界形态；未知输入的错误/返回值已由非法实参维或 normal 用例覆盖。")
_exclude(["API-GLB-095"], "boundary",
         "未知类型名在解释器/IL 抛错、VM 返回 null，跨模式不一致，见 changes/Todo.md。")
_exclude(["API-GLB-106"], "boundary",
         "零参 Tuple() 在 IL 返回 null（ILangList 断言），三模式不可执行，见 changes/Todo.md。")
_exclude(["API-GLB-114"], "boundary",
         "断言的真值通过（normal 用例）与假值失败（Error 用例）已分别覆盖，无独立边界形态。")

for _special in ("API-GLB-008", "API-GLB-063", "API-GLB-115"):
    for _dim in ("normal", "invalid_args_negative", "return_value_and_type"):
        EXCLUDED.setdefault(_special, {})[_dim] = _GLB_SPECIALIZED

_exclude([f"API-GLB-{n:03d}" for n in [1, 2, 3, 4, 5]], "invalid_args_negative",
         "异步组合入口依赖 Task/取消令牌实参，非法输入错误为宿主异常且跨模式不一致，本轮未建立契约。")
_exclude([f"API-GLB-{n:03d}"
          for n in list(range(9, 17)) + [18, 19, 20] + list(range(22, 29)) + list(range(32, 62))],
         "invalid_args_negative", _GLB_CONCURRENCY_INVALID)
_exclude(["API-GLB-029"], "invalid_args_negative",
         "解释器对非整数实参抛宿主 InvalidCastException（不被 try/catch 捕获），VM 静默接受；无统一契约。")
_exclude([f"API-GLB-{n:03d}" for n in [17, 21, 30, 31, 62, 69, 91]], "invalid_args_negative",
         "零参入口，无实参可非法。")
_exclude([f"API-GLB-{n:03d}" for n in [66, 67]], "invalid_args_negative", _GLB_INTERACTIVE)
_exclude(["API-GLB-064"], "invalid_args_negative",
         "非字符串实参被静默接受（返回 null），无错误契约。")
_exclude([f"API-GLB-{n:03d}" for n in [65, 68, 90, 103]], "invalid_args_negative",
         "接受任意值，无非法实参形态。")
_exclude([f"API-GLB-{n:03d}" for n in [70, 74, 78, 97, 99]], "invalid_args_negative",
         "非预期实参被静默接受并返回 false/序列化结果，无错误契约。")
_exclude(["API-GLB-072", "API-GLB-073"], "invalid_args_negative",
         "路径错误为宿主 I/O 异常，未建立三模式契约。")
_exclude(["API-GLB-089"], "invalid_args_negative",
         "非整数实参被静默接受（返回可操作锁），无错误契约。")
_exclude([f"API-GLB-{n:03d}" for n in [92, 94, 96, 100, 101]], "invalid_args_negative",
         _GLB_REFLECTION_INVALID)
_exclude(["API-GLB-095"], "invalid_args_negative",
         "未知类型名：解释器/IL 抛错、VM 返回 null，跨模式不一致，见 changes/Todo.md。")
_exclude(["API-GLB-098", "API-GLB-102"], "invalid_args_negative",
         "仅能以参数个数不匹配触发，IL 在编译期校验（ARGUMENT_ERROR），无运行时错误契约。")
_exclude(["API-GLB-104"], "invalid_args_negative",
         "非可调用实参：VM 静默接受、IL 生成无效 IL（IL001），无统一契约，见 changes/Todo.md。")
_exclude(["API-GLB-105"], "invalid_args_negative",
         "非法输入形态返回值跨模式不一致（ToObj 在 VM 静默接受），无错误契约，见 changes/Todo.md。")
_exclude(["API-GLB-106"], "invalid_args_negative",
         "任意参数个数均合法，无非法实参形态。")
_exclude([f"API-GLB-{n:03d}" for n in [109, 111]], "invalid_args_negative",
         "VM 静默接受非字符/非集合实参，与解释器/IL 类型错误不一致。")
_exclude(["API-GLB-113"], "invalid_args_negative",
         "仅接受任意单值，无非法实参形态；参数个数错误在 IL 为编译期校验。")

# ---- API-STC（静态类）不适用维度 ----
# 命名/非法实参/错误形态的系统性跨模式差异见 changes/Todo.md 与 test.md §R3。
_STC_ZERO_ARG = "零参/属性访问入口，不存在命名实参形态。"
_STC_PROPERTY_INVALID = "属性访问入口（Task.Factory / TaskScheduler.Default），非法实参只作用于其后的方法调用；无独立非法实参形态。"
_STC_TASK_ERROR_PROXY = ("任务异常传播在解释器/VM 抛宿主 Exception（非 Old8Exception），框架禁止视为语言错误；"
                         "仅 API-STC-008 的 FromException().Await() 以 RUNTIME_ERROR 覆盖，见 changes/Todo.md。")
_STC_TR_REPORT_ERROR = "报告打印入口无独立错误形态；失败统计与报告输出由 TR009/TR002 覆盖。"
_STC_MOCK_VERIFY_ERR = ("Mock 验证失败在解释器/VM 抛宿主 Exception（不可被语言 try/catch 捕获），"
                        "框架禁止视为语言错误，见 changes/Todo.md。")
_STC_MOCK_NAMED_VM_MISMATCH = ("VM 静态类参数名表与实现签名不一致（StubReturns/PrintCalls），命名调用在 VM 报元数错误；"
                               "f/IL 拒绝命名参数，见 changes/Todo.md。")
_STC_MOCK_VERIFY_NAMED = ("VM 接受命名参数但验证成功路径需要 MockObject 实例记录调用，VM 未分派实例方法；"
                          "f/IL 拒绝命名参数，无法构造正向命名契约，见 changes/Todo.md。")

_exclude([f"API-STC-{n:03d}" for n in [6, 13, 14, 43, 45, 46, 47, 50]],
         "named_args", _STC_ZERO_ARG)
_exclude(["API-STC-061", "API-STC-063"], "named_args", _STC_MOCK_NAMED_VM_MISMATCH)
_exclude(["API-STC-056", "API-STC-059", "API-STC-060"], "named_args", _STC_MOCK_VERIFY_NAMED)

_exclude(["API-STC-011"], "invalid_args_negative", _STC_PROPERTY_INVALID)
_exclude(["API-STC-014"], "invalid_args_negative",
         _STC_PROPERTY_INVALID + "VM 对 Default(1) 静默接受，无统一错误契约。")

_exclude([f"API-STC-{n:03d}" for n in [1, 2, 3, 4, 5, 6, 7, 9, 10, 11]],
         "error_behavior", _STC_TASK_ERROR_PROXY)
_exclude([f"API-STC-{n:03d}" for n in [12, 13, 14]],
         "error_behavior", "Thread/TaskScheduler 入口无错误形态（Sleep 正常返回，CurrentThread 无参，Default 为属性）。")
_exclude([f"API-STC-{n:03d}" for n in [48, 49, 50]],
         "error_behavior", _STC_TR_REPORT_ERROR)
_exclude([f"API-STC-{n:03d}" for n in [52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63]],
         "error_behavior", _STC_MOCK_VERIFY_ERR)

# ---- API-MOD Math 模块不适用维度 ----
_MOD_MATH_CONSTANT = "零参常量入口（GetPi/GetE），不存在边界输入形态。"
_MOD_MATH_RANDOM_BOUNDARY = "随机入口无确定性边界契约；RandomInt 边界 min==max 在全部模式抛宿主异常（maxValue 必须大于 minValue）。"
_MOD_MATH_VECTOR_INVALID = ("向量入口缺参/错参形态在解释器/VM 抛宿主 InvalidCastException（无法转 double[]），"
                            "不可被语言 try/catch 捕获，框架禁止视为语言错误，见 changes/Todo.md。")

_exclude(["API-MOD-081", "API-MOD-082"], "boundary", _MOD_MATH_CONSTANT)
_exclude(["API-MOD-101", "API-MOD-102"], "boundary", _MOD_MATH_RANDOM_BOUNDARY)
_exclude([f"API-MOD-{n:03d}" for n in [103, *range(105, 117)]],
         "invalid_args_negative", _MOD_MATH_VECTOR_INVALID)

# ---- API-MOD OS / Terminal 不适用维度 ----
_exclude(["API-MOD-001"], "boundary", "OsInfo 零参环境信息入口，无边界输入形态。")
_exclude(["API-MOD-002"], "boundary",
         "Process 空命令在解释器抛宿主异常（不可捕获），VM/IL 为语言错误，无三模式统一边界契约，见 changes/Todo.md。")
_exclude(["API-MOD-034"], "boundary", "Beep 为零参入口，无边界输入形态。")

# ---- API-MOD Time 模块不适用维度 ----
_MOD_TIME_NO_BOUNDARY = "当前时刻/计时器类入口无边界输入形态（输出依赖运行时刻）。"
_MOD_TIME_FORMAT_CRASH = ("额外实参在解释器被当作格式串，抛宿主 FormatException（不可捕获），VM/IL 为语言错误；"
                          "无三模式统一非法实参契约，见 changes/Todo.md。")

_exclude([f"API-MOD-{n:03d}" for n in [45, 46, 47, 48, 49, 52, 53, 54, 56, 57, 58, 59, 60, 61]],
         "boundary", _MOD_TIME_NO_BOUNDARY)
_exclude(["API-MOD-045", "API-MOD-046"], "invalid_args_negative", _MOD_TIME_FORMAT_CRASH)

# ---- API-MOD Csv 模块不适用维度 ----
_MOD_CSV_EMPTY_CRASH = ("空 CSV 内容/空文件触发宿主异常（CsvException/ArgumentNullException，解释器不可捕获），"
                        "VM/IL 为 RUNTIME_ERROR，无三模式统一边界契约，见 changes/Todo.md。")
_exclude(["API-MOD-134", "API-MOD-136"], "boundary", _MOD_CSV_EMPTY_CRASH)

# ---- API-MOD TemplateEngine 模块不适用维度 ----
_MOD_TEMPLATE_EMPTY_CRASH = ("空模板文本触发宿主异常（模板未加载 InvalidOperationException，解释器不可捕获），"
                             "VM/IL 为 RUNTIME_ERROR，无三模式统一边界契约，见 changes/Todo.md。")
_exclude(["API-MOD-148", "API-MOD-149"], "boundary", _MOD_TEMPLATE_EMPTY_CRASH)

# ---- API-MOD Vector 模块不适用维度 ----
_MOD_VEC_ZERO_PROP = "Zero 为零值常量静态属性，其取值即边界值本身，无独立输入形态。"
_MOD_VEC_STATIC_ALIAS = ("静态成员经模块别名/选择性导入访问在 IL/VM 不完整（IL 编译失败或 VM 未分派），"
                         "直接模块路径已在 normal 覆盖，见 changes/Todo.md。")
_MOD_VEC_ZEROARG_EXTRA = ("零参方法的多余实参在解释器被忽略（正常返回），VM/IL 抛语言错误，"
                          "无三模式统一非法实参契约，见 changes/Todo.md。")
_MOD_VEC_UNIT_INVALID = ("VectorN.Unit 的缺参/越界索引在 IL 抛宿主异常（不可捕获），"
                         "无三模式统一非法实参契约，见 changes/Todo.md。")

_VEC_STATICS = ["API-MOD-165", "API-MOD-181", "API-MOD-197", "API-MOD-212", "API-MOD-213"]
_exclude(["API-MOD-165", "API-MOD-181", "API-MOD-197", "API-MOD-213"], "boundary", _MOD_VEC_ZERO_PROP)
_exclude(["API-MOD-212"], "boundary",
         "Unit 静态工厂的常规索引已在 normal 覆盖；越界索引属于非法实参形态（IL 抛宿主异常），无独立边界契约。")
_exclude(_VEC_STATICS, "import_alias_and_selective", _MOD_VEC_STATIC_ALIAS)
_exclude(["API-MOD-165", "API-MOD-181", "API-MOD-197", "API-MOD-213"], "invalid_args_negative",
         "Zero 为静态属性，无调用实参形态。")
_exclude(["API-MOD-212"], "invalid_args_negative", _MOD_VEC_UNIT_INVALID)
_exclude([f"API-MOD-{n:03d}" for n in [156, 172, 188, 204, 163, 179, 195, 211, 159, 175, 191, 210]],
         "invalid_args_negative", _MOD_VEC_ZEROARG_EXTRA)

# ---- API-MOD MachineLearning 模块不适用维度 ----
_MOD_ML_ARITY_HOST_CRASH = ("缺参形态在解释器/VM 抛宿主异常（不可捕获），IL 为语言错误，"
                            "无三模式统一非法实参契约，见 changes/Todo.md。")
_exclude(["API-MOD-263", "API-MOD-264", "API-MOD-267"], "invalid_args_negative", _MOD_ML_ARITY_HOST_CRASH)

# ---- API-MOD Database 模块不适用维度 ----
_exclude(["API-MOD-288"], "invalid_args_negative",
         "CreateInMemoryConnection 为零参入口，多余实参在三模式均被一致忽略（无错误形态），不存在负例契约。")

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
    "API-MOD-207": ("ApiVectorModuleConformanceTests.VectorNNormalize_IsDeclaredUnexecutableNormalizeZeroVector", "VectorN(params double[]) 无法由三参数调用，Normalize 仅零向量可执行且归一化除零；探针单列宿主异常。"),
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
        entry["excludedDimensions"] = EXCLUDED.get(api_id, {})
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
