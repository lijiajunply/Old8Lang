namespace Old8Lang.AST;

/// <summary>类属性的语法与运行时共享命名约定（语法程序集，三后端均引用）。</summary>
public static class PropertyRuntime
{
    public const string FieldPrefix = "__o8prop_";
    public const string GetterPrefix = "__o8prop_get_";
    public const string SetterPrefix = "__o8prop_set_";
    public const string InitSetterPrefix = "__o8prop_init_";
    public const string RequiredMarkerPrefix = "__o8required_";

    public static string BackingFieldName(string propertyName) => FieldPrefix + propertyName;
    public static string GetterName(string propertyName) => GetterPrefix + propertyName;
    public static string SetterName(string propertyName) => SetterPrefix + propertyName;
    public static string InitSetterName(string propertyName) => InitSetterPrefix + propertyName;
    public static string RequiredMarkerName(string propertyName) => RequiredMarkerPrefix + propertyName;
    public static bool IsHiddenName(string name) => name.StartsWith(FieldPrefix, StringComparison.Ordinal) ||
                                                    name.StartsWith(RequiredMarkerPrefix, StringComparison.Ordinal);
}
