using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Semantic;

namespace Old8Lang.AST.Statement;

/// <summary>
/// SetStatement 的编译期辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class SetStatementRuntimeExtensions
{

    internal static bool IsNumericType(Type type) => type == typeof(int) || type == typeof(double) ||
                                                     type == typeof(float) || type == typeof(long) ||
                                                     type == typeof(short) || type == typeof(byte);

    internal static void EmitNumericConversion(ILGenerator ilGenerator, Type targetType)
    {
        ilGenerator.Emit(targetType == typeof(double) ? OpCodes.Conv_R8 :
            targetType == typeof(float) ? OpCodes.Conv_R4 :
            targetType == typeof(long) ? OpCodes.Conv_I8 :
            targetType == typeof(short) ? OpCodes.Conv_I2 :
            targetType == typeof(byte) ? OpCodes.Conv_U1 : OpCodes.Conv_I4);
    }


    /// <summary>
    /// IL 编译期可解析的自定义类型名：类、泛型类与全局静态类注册表。
    /// 未知名字不当作可空引用，空值写入按非可空处理。
    /// </summary>
    private static Func<string, bool> IsKnownDeclaredType(LocalManager local) => name =>
        local.ClassVar.ContainsKey(name) ||
        local.GenericClasses.ContainsKey(name) ||
        local.GlobalStaticClasses.ContainsKey(name);
    extension(SetStatement node)
    {
        /// <summary>
        /// 计算全局槽位赋值右侧表达式的静态类型。
        /// </summary>
        internal Type ComputeGlobalValueType(LocalManager local)
        {
            if (node.Id is not null && !string.IsNullOrEmpty(node.Id.AssumptionType))
            {
                var annotatedType = node.Id.Accept(new TypeInferenceVisitor(local));
                if (annotatedType is not null && annotatedType != typeof(object) && annotatedType != typeof(void))
                {
                    return annotatedType;
                }
            }

            var valueType = node.Value.Accept(new TypeInferenceVisitor(local));
            return valueType is null || valueType == typeof(void) ? typeof(object) : valueType;
        }

        /// <summary>
        /// 如果赋值目标是运行期全局槽位，生成槽位写入并返回 true。
        /// </summary>
        /// <remarks>
        /// 顶层管理器只对被提升的变量写槽位；函数体管理器对「已经是槽位」或
        /// 「在顶层声明过但尚未提升」的变量写槽位，后者由分析阶段兜底提升。
        /// 参数、局部变量、闭包单元和字段始终优先，不能被全局槽位遮蔽。
        /// </remarks>
        internal bool TryEmitGlobalStore(ILGenerator ilGenerator, LocalManager local)
        {
            if (node.Id is null || string.IsNullOrEmpty(node.Id.IdName))
            {
                return false;
            }

            var name = node.Id.IdName;
            var globals = local.Globals;
            if (globals is null)
            {
                return false;
            }

            // 模块内联时导入方的同名裸名局部变量已存在，但模块自己的顶层赋值必须写自己的隔离槽位，
            // 否则槽位永远没有值，模块函数读取时按「名称未定义」失败（批次 51）。
            var ownModuleTopLevel = local.IsTopLevelScope && globals.IsOwnModuleSlotScoped(name);
            if (local.IsCatchShadowed(name) ||
                (!ownModuleTopLevel &&
                 (local.LocalVar.ContainsKey(name) ||
                  local.ArgumentIndices.ContainsKey(name) ||
                  local.CapturedLocals.ContainsKey(name) ||
                  local.FieldVar.ContainsKey(name))))
            {
                return false;
            }

            string slotName;
            if (!globals.IsSlotScoped(name))
            {
                // 函数体给顶层变量赋值：分析阶段通常已经提升过；这里兜底处理遗漏。
                if (local.IsTopLevelScope || !globals.IsGlobalScoped(name))
                {
                    return false;
                }

                slotName = globals.ResolveSlotName(name);
                globals.Promote(slotName);
            }
            else
            {
                // 被导入模块的顶层变量按「模块 + 变量名」隔离槽位（批次 44）。
                slotName = globals.ResolveSlotName(name);
            }

            // 先求值：部分节点（如一元运算）只有在 LoadIlValue 之后才会缓存真实类型。
            // 注意区分「栈上实际类型 stackType」与「槽位目标类型 targetType」：
            // 带类型注解（如 result:int <- decorated()）时，栈上可能是 object，必须按真实栈类型交给 EmitStore，
            // 否则会把已装箱的引用直接当作 int32 再次 box，写入垃圾整数。
            Type stackType;
            Type targetType;

            // 空花括号在语法层默认是列表；显式 dict 注解仍需生成真正的空字典。
            if ((node.Value is ListLiteralExpression { Elements.Count: 0 } or ListLangValue { Value.Count: 0, Values.Count: 0 }) &&
                node.Id.AssumptionType is not null &&
                (node.Id.AssumptionType.Equals("dict", StringComparison.OrdinalIgnoreCase) ||
                 node.Id.AssumptionType.Equals("dictionary", StringComparison.OrdinalIgnoreCase)))
            {
                new DictionaryLangValue(position: node.Value.Position).Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                stackType = typeof(Dictionary<object, object>);
                targetType = stackType;
            }
            else
            {
                node.Value.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var inferred = node.Value.Accept(new TypeInferenceVisitor(local));
                stackType = inferred is null || inferred == typeof(void) ? typeof(object) : inferred;
                targetType = node.ComputeGlobalValueType(local);
            }

            var slotType = globals.GetType(slotName);
            if (slotType == typeof(void))
            {
                slotType = typeof(object);
            }

            // 分析阶段可能因 null 起步或类型合并而保守保留 object（may-be-null），
            // 不能按单次赋值的右值类型把槽位收窄：否则后续 null 写入会对值类型槽 unbox 崩溃。
            if (slotType != targetType && slotType != typeof(object))
            {
                var compatible =
                    (slotType == typeof(double) && targetType == typeof(int)) ||
                    (!slotType.IsValueType && slotType.IsAssignableFrom(targetType));
                if (!compatible)
                {
                    slotType = typeof(object);
                    globals.Types[slotName] = slotType;
                }
            }

            local.LocalVarTypes[name] = slotType;

            // 全局绑定保留声明注解：动态推断为 object 的空值写入必须在写槽前按原注解拒绝，
            // 不能靠 object 槽、拆箱或 CLR 默认值代替语言校验（G1/R05、R06）。
            // 栈上已是值类型时不可能为 null，无需守卫；未知类型名同样不接受 null。
            // 无注解写入按运行期「当前有效注解」校验：del 清除后跳过，换类型重声明后改用新注解；
            // 带注解的显式声明永远按自身注解守卫，并在写槽后记录为当前有效注解。
            var annotation = globals.GetAnnotation(slotName);
            var guardAnnotation = DeletionAnalysis.IsConstAnnotation(annotation)
                ? annotation["const".Length..].Trim()
                : annotation;
            var hasOwnAnnotation = !string.IsNullOrEmpty(node.Id.AssumptionType);
            if (hasOwnAnnotation)
            {
                guardAnnotation = node.Id.AssumptionType!.Trim();
                if (DeletionAnalysis.IsConstAnnotation(guardAnnotation))
                {
                    guardAnnotation = guardAnnotation["const".Length..].Trim();
                }
            }

            var guardAcceptsNull = TypeChecker.AcceptsNullAnnotation(guardAnnotation, IsKnownDeclaredType(local));
            if (!stackType.IsValueType)
            {
                if (hasOwnAnnotation)
                {
                    if (!guardAcceptsNull)
                    {
                        ilGenerator.Emit(OpCodes.Dup);
                        ilGenerator.Emit(OpCodes.Ldstr, name);
                        ilGenerator.Emit(OpCodes.Ldstr, guardAnnotation);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullableValueTypeWrite))!);
                    }
                }
                else if (guardAnnotation.Length > 0)
                {
                    var guardAnnotationLocal = ilGenerator.DeclareLocal(typeof(string));
                    var guardDoneLabel = ilGenerator.DefineLabel();
                    RuntimeGlobals.EmitLoadGuardAnnotation(ilGenerator, slotName, guardAnnotation, guardAcceptsNull);
                    ilGenerator.Emit(OpCodes.Stloc, guardAnnotationLocal);
                    ilGenerator.Emit(OpCodes.Ldloc, guardAnnotationLocal);
                    ilGenerator.Emit(OpCodes.Brfalse, guardDoneLabel);
                    ilGenerator.Emit(OpCodes.Dup);
                    ilGenerator.Emit(OpCodes.Ldstr, name);
                    ilGenerator.Emit(OpCodes.Ldloc, guardAnnotationLocal);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullableValueTypeWrite))!);
                    ilGenerator.MarkLabel(guardDoneLabel);
                }
            }

            if (hasOwnAnnotation)
            {
                RuntimeGlobals.EmitMarkAnnotationActive(ilGenerator, slotName, guardAnnotation, guardAcceptsNull);
            }

            if (local.IsPersistedAssemblyMode && local.PersistedTypeBuilder is not null)
            {
                if (!local.PersistedGlobalFields.TryGetValue(slotName, out var field))
                {
                    var fieldType = slotType == typeof(void) ? typeof(object) : slotType;
                    field = local.PersistedTypeBuilder.DefineField(
                        $"__global_{slotName}",
                        fieldType,
                        System.Reflection.FieldAttributes.Public | System.Reflection.FieldAttributes.Static);
                    local.PersistedGlobalFields[slotName] = field;
                }

                if (stackType != field.FieldType)
                {
                    if (field.FieldType == typeof(object) && stackType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, stackType);
                    }
                    else if (stackType == typeof(object) && field.FieldType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Unbox_Any, field.FieldType);
                    }
                    else if (field.FieldType == typeof(double) && stackType == typeof(int))
                    {
                        ilGenerator.Emit(OpCodes.Conv_R8);
                    }
                    else if (field.FieldType == typeof(int) && stackType == typeof(double))
                    {
                        ilGenerator.Emit(OpCodes.Conv_I4);
                    }
                    else if (!field.FieldType.IsValueType && !field.FieldType.IsAssignableFrom(stackType))
                    {
                        ilGenerator.Emit(OpCodes.Castclass, field.FieldType);
                    }
                }

                ilGenerator.Emit(OpCodes.Stsfld, field);
                return true;
            }

            RuntimeGlobals.EmitStore(ilGenerator, slotName, slotType, stackType);
            return true;
        }
    }
}
