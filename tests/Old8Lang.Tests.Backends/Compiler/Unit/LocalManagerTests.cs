using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;

namespace Old8Lang.Tests.Backends.Compiler.Unit;

public class LocalManagerTests
{
    [Fact]
    public void LocalManager_New_CreatesNewInstance()
    {
        // Arrange
        var localManager = new LocalManager { FilePath = "test.old8" };
        
        // Act
        var result = localManager.New();
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.NotSame(localManager, result);
        Assert.Equal("test.old8", result.FilePath);
    }
    
    [Fact]
    public void LocalManager_Clone_CreatesDeepCopy()
    {
        // Arrange
        var localManager = new LocalManager { FilePath = "test.old8" };
        
        // Act
        var result = localManager.Clone();
        
        // Assert
        Assert.NotNull(result); Assert.NotSame(null, result);
        Assert.NotSame(localManager, result);
        Assert.Equal(localManager.FilePath, result.FilePath);
        Assert.Equal(localManager.InClassEnv, result.InClassEnv);
        Assert.Equal(localManager.BreakLabel, result.BreakLabel);
        Assert.Equal(localManager.ContinueLabel, result.ContinueLabel);
    }
    
    [Fact]
    public void LocalManager_IsHasVar_ReturnsFalseForNonExistentVar()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        var result = localManager.IsHasVar("nonExistentVar");
        
        // Assert
        Assert.Equal(false, result);
    }
    
    [Fact]
    public void LocalManager_GetCount_ReturnsZeroForEmptyManager()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        var result = localManager.GetCount();
        
        // Assert
        Assert.Equal(0, result);
    }
    
    [Fact]
    public void LocalManager_FilePath_CanBeSet()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        localManager.FilePath = "new_path.old8";
        
        // Assert
        Assert.Equal("new_path.old8", localManager.FilePath);
    }
    
    [Fact]
    public void LocalManager_IsInFinallyBlock_DefaultIsFalse()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        var result = localManager.IsInFinallyBlock;
        
        // Assert
        Assert.Equal(false, result);
    }
    
    [Fact]
    public void LocalManager_IsInFinallyBlock_CanBeSet()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        localManager.IsInFinallyBlock = true;
        
        // Assert
        Assert.Equal(true, localManager.IsInFinallyBlock);
    }
    
    [Fact]
    public void LocalManager_LocalVar_Management()
    {
        // Arrange
        var localManager = new LocalManager();
        var dynamicMethod = new DynamicMethod("TestMethod", typeof(void), null);
        var ilGenerator = dynamicMethod.GetILGenerator();
        var localBuilder = ilGenerator.DeclareLocal(typeof(int));
        
        // Act
        localManager.AddLocalVar("testVar", localBuilder);
        
        // Assert
        Assert.Equal(true, localManager.IsHasVar("testVar"));
        Assert.Equal(1, localManager.GetCount());
        Assert.Equal(localBuilder, localManager.GetLocalVar("testVar"));
        
        // Act - Remove local var
        localManager.RemoveLocalVar("testVar");
        
        // Assert
        Assert.Equal(false, localManager.IsHasVar("testVar"));
        Assert.Equal(0, localManager.GetCount());
        Assert.Null(localManager.GetLocalVar("testVar"));
    }
    
    [Fact]
    public void LocalManager_Restore_FromClonedInstance()
    {
        // Arrange
        var localManager = new LocalManager { FilePath = "original.old8" };
        var dynamicMethod = new DynamicMethod("TestMethod", typeof(void), null);
        var ilGenerator = dynamicMethod.GetILGenerator();
        var localBuilder = ilGenerator.DeclareLocal(typeof(int));
        localManager.AddLocalVar("testVar", localBuilder);
        
        // Act
        var cloned = localManager.Clone();
        cloned.FilePath = "cloned.old8";
        var newLocalBuilder = ilGenerator.DeclareLocal(typeof(string));
        cloned.AddLocalVar("newVar", newLocalBuilder);
        
        localManager.Restore(cloned);
        
        // Assert
        Assert.Equal("cloned.old8", localManager.FilePath);
        Assert.Equal(true, localManager.IsHasVar("testVar"));
        Assert.Equal(true, localManager.IsHasVar("newVar"));
        Assert.Equal(2, localManager.GetCount());
    }
    
    [Fact]
    public void LocalManager_ValidateType_CompatibleTypes()
    {
        // Arrange
        var localManager = new LocalManager();
        var position = new SourcePosition(1, 1);
        
        // Act & Assert
        Assert.Equal(true, localManager.ValidateType(typeof(object), typeof(string), position));
        Assert.Equal(true, localManager.ValidateType(typeof(int), typeof(int), position));
    }
    
    [Fact]
    public void LocalManager_FuncParameters_Management()
    {
        // Arrange
        var localManager = new LocalManager();
        var parameters = new List<LangId> { new("param1"), new("param2") };
        
        // Act
        localManager.FuncParameters["testFunc"] = parameters;
        
        // Assert
        Assert.Equal(true, localManager.FuncParameters.ContainsKey("testFunc"));
        Assert.Equal(2, localManager.FuncParameters["testFunc"].Count);
        Assert.Equal("param1", localManager.FuncParameters["testFunc"][0].IdName);
        Assert.Equal("param2", localManager.FuncParameters["testFunc"][1].IdName);
    }
    
    [Fact]
    public void LocalManager_ClassVar_Management()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        localManager.ClassVar["TestClass"] = typeof(int);
        
        // Assert
        Assert.Equal(true, localManager.ClassVar.ContainsKey("TestClass"));
        Assert.Equal(typeof(int), localManager.ClassVar["TestClass"]);
    }
    
    [Fact]
    public void LocalManager_FieldVar_Management()
    {
        // Arrange
        var localManager = new LocalManager();
        var fieldInfo = typeof(string).GetField("Empty")!;
        
        // Act
        localManager.FieldVar["testField"] = fieldInfo;
        
        // Assert
        Assert.Equal(true, localManager.FieldVar.ContainsKey("testField"));
        Assert.Equal(fieldInfo, localManager.FieldVar["testField"]);
    }
    
    [Fact]
    public void LocalManager_DelegateVar_Management()
    {
        // Arrange
        var localManager = new LocalManager();
        var methodInfo = typeof(Console).GetMethod("WriteLine", [typeof(string)])!;
        
        // Act
        localManager.DelegateVar["testDelegate"] = methodInfo;
        
        // Assert
        Assert.Equal(true, localManager.DelegateVar.ContainsKey("testDelegate"));
        Assert.Equal(methodInfo, localManager.DelegateVar["testDelegate"]);
    }
    
    [Fact]
    public void LocalManager_LocalVarTypes_Management()
    {
        // Arrange
        var localManager = new LocalManager();
        
        // Act
        localManager.LocalVarTypes["testVar"] = typeof(int);
        
        // Assert
        Assert.Equal(true, localManager.LocalVarTypes.ContainsKey("testVar"));
        Assert.Equal(typeof(int), localManager.LocalVarTypes["testVar"]);
    }
    
    [Fact]
    public void LocalManager_BreakAndContinueLabels()
    {
        // Arrange
        var localManager = new LocalManager();
        var dynamicMethod = new DynamicMethod("TestMethod", typeof(void), null);
        var ilGenerator = dynamicMethod.GetILGenerator();
        var breakLabel = ilGenerator.DefineLabel();
        var continueLabel = ilGenerator.DefineLabel();
        
        // Act
        localManager.BreakLabel = breakLabel;
        localManager.ContinueLabel = continueLabel;
        
        // Assert
        Assert.Equal(breakLabel, localManager.BreakLabel);
        Assert.Equal(continueLabel, localManager.ContinueLabel);
    }

    [Fact]
    public void LocalManager_CloneAndRestore_PreserveCollectionState()
    {
        // Arrange
        var dynamicMethod = new DynamicMethod("CloneRestoreTestMethod", typeof(void), null);
        var ilGenerator = dynamicMethod.GetILGenerator();
        var localBuilder = ilGenerator.DeclareLocal(typeof(int));
        var flagBuilder = ilGenerator.DeclareLocal(typeof(bool));
        var method = typeof(Math).GetMethod(nameof(Math.Abs), [typeof(int)])!;
        var field = typeof(string).GetField(nameof(string.Empty))!;
        var logicalType = new PrimitiveTypeInfo("int");
        var source = new LocalManager { FilePath = "clone.old8" };

        source.LocalVar["x"] = localBuilder;
        source.DelegateVar["f"] = method;
        source.ClassVar["C"] = typeof(int);
        source.FieldVar["fld"] = field;
        source.LocalVarAnnotations["x"] = "int";
        source.InheritedLocalVarAnnotations["y"] = "string";
        source.ReadonlyNames.Add("c");
        source.InheritedReadonlyNames.Add("d");
        source.AnnotationClearedFlags["x"] = flagBuilder;
        source.DeletionValidityFlags["x"] = flagBuilder;
        source.LockedNames.Add("l");
        source.LocalDelegateReturnTypes["f"] = typeof(int);
        source.LocalDelegateTypes["f"] = typeof(int);
        source.FuncParameters["f"] = [new LangId("p")];
        source.ArgumentIndices["p"] = 0;
        source.GlobalStaticClasses["S"] = new IntLangValue(1);
        source.InferredFunctionParamTypes["f"] = [typeof(int)];
        source.InferredFunctionReturnTypes["f"] = typeof(int);
        source.PrecomputedSlotTypes["x"] = typeof(int);
        source.LogicalVarTypes["x"] = logicalType;
        source.NarrowedVarTypes["x"] = typeof(int);
        source.CapturedLocals["cap"] = new CapturedLocal(0, typeof(int));

        // Act
        var cloned = source.Clone();

        // Assert：克隆复制全部集合
        Assert.Equal("clone.old8", cloned.FilePath);
        Assert.Same(localBuilder, cloned.LocalVar["x"]);
        Assert.Same(method, cloned.DelegateVar["f"]);
        Assert.Equal(typeof(int), cloned.ClassVar["C"]);
        Assert.Same(field, cloned.FieldVar["fld"]);
        Assert.Equal("int", cloned.LocalVarAnnotations["x"]);
        Assert.Equal("string", cloned.InheritedLocalVarAnnotations["y"]);
        Assert.Contains("c", cloned.ReadonlyNames);
        Assert.Contains("d", cloned.InheritedReadonlyNames);
        Assert.Same(flagBuilder, cloned.AnnotationClearedFlags["x"]);
        Assert.Same(flagBuilder, cloned.DeletionValidityFlags["x"]);
        Assert.Contains("l", cloned.LockedNames);
        Assert.Equal(typeof(int), cloned.LocalDelegateReturnTypes["f"]);
        Assert.Equal(typeof(int), cloned.LocalDelegateTypes["f"]);
        Assert.Equal("p", cloned.FuncParameters["f"][0].IdName);
        Assert.Equal(0, cloned.ArgumentIndices["p"]);
        Assert.IsType<IntLangValue>(cloned.GlobalStaticClasses["S"]);
        Assert.Equal(typeof(int), cloned.InferredFunctionParamTypes["f"]![0]);
        Assert.Equal(typeof(int), cloned.InferredFunctionReturnTypes["f"]);
        Assert.Equal(typeof(int), cloned.PrecomputedSlotTypes["x"]);
        Assert.Same(logicalType, cloned.LogicalVarTypes["x"]);
        Assert.Equal(typeof(int), cloned.NarrowedVarTypes["x"]);
        Assert.Equal(0, cloned.CapturedLocals["cap"].Index);

        // Act：改写当前状态后用克隆快照恢复
        source.LocalVar.Clear();
        source.DelegateVar.Remove("f");
        source.DelegateVar["g"] = method;
        source.ClassVar["C"] = typeof(string);
        source.LocalVarAnnotations["x"] = "changed";
        source.Restore(cloned);

        // Assert：Restore 替换克隆覆盖的集合，声明注解不在恢复范围内（与原语义一致）
        Assert.Same(localBuilder, source.LocalVar["x"]);
        Assert.Equal(true, source.DelegateVar.ContainsKey("f"));
        Assert.Equal(false, source.DelegateVar.ContainsKey("g"));
        Assert.Equal(typeof(int), source.ClassVar["C"]);
        Assert.Equal("changed", source.LocalVarAnnotations["x"]);
    }
}