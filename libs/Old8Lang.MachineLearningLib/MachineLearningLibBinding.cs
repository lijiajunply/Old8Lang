using Microsoft.ML;
using Microsoft.ML.Data;

namespace Old8Lang.MachineLearningLib;

/// <summary>
/// Old8Lang 机器学习库绑定类
/// </summary>
public static class MachineLearningLibBinding
{
    private static MLContextWrapper? _mlContext;

    /// <summary>
    /// 初始化 ML 上下文
    /// </summary>
    public static void InitMlContext(int? seed = null)
    {
        _mlContext = new MLContextWrapper(seed);
    }

    /// <summary>
    /// 从 CSV 文件加载数据
    /// </summary>
    public static object LoadDataFromCsv(string filePath, bool hasHeader = true, string separatorChar = ",")
    {
        EnsureMlContextInitialized();
        return _mlContext!.DataLoader.LoadFromCsv(filePath, hasHeader, separatorChar[0]);
    }

    /// <summary>
    /// 拆分数据为训练集和测试集
    /// </summary>
    public static List<object?> SplitData(IDataView data, double testFraction = 0.2)
    {
        EnsureMlContextInitialized();
        var (trainSet, testSet) = _mlContext!.DataLoader.SplitData(data, testFraction);

        return [trainSet, testSet];
    }

    /// <summary>
    /// 训练逻辑回归二分类模型。标签列不必是 Boolean：数值 0/1 与文本 "true"/"false"
    /// 会在绑定层按布尔语义规范化后再交给 ML.NET。
    /// </summary>
    public static MlModelHandle TrainLogisticRegression(IDataView trainData, string labelColumn = "Label")
    {
        EnsureMlContextInitialized();
        var normalized = NormalizeClassificationLabel(trainData, labelColumn, nameof(TrainLogisticRegression));
        return new MlModelHandle(
            _mlContext!.ClassificationTrainer.TrainLogisticRegression(normalized, labelColumn));
    }

    /// <summary>
    /// 训练快速树二分类模型。标签列规范化口径同 <see cref="TrainLogisticRegression"/>。
    /// </summary>
    public static MlModelHandle TrainFastTreeClassification(IDataView trainData, string labelColumn = "Label",
        int numberOfTrees = 100, int numberOfLeaves = 20)
    {
        EnsureMlContextInitialized();
        var normalized = NormalizeClassificationLabel(trainData, labelColumn, nameof(TrainFastTreeClassification));
        return new MlModelHandle(
            _mlContext!.ClassificationTrainer.TrainFastTree(normalized, labelColumn, numberOfTrees, numberOfLeaves));
    }

    /// <summary>
    /// 训练 SDCA 回归模型
    /// </summary>
    public static MlModelHandle TrainSdcaRegression(IDataView trainData, string labelColumn = "Label")
    {
        EnsureMlContextInitialized();
        return new MlModelHandle(_mlContext!.RegressionTrainer.TrainSdca(trainData, labelColumn));
    }

    /// <summary>
    /// 训练快速树回归模型
    /// </summary>
    public static MlModelHandle TrainFastTreeRegression(IDataView trainData, string labelColumn = "Label",
        int numberOfTrees = 100, int numberOfLeaves = 20)
    {
        EnsureMlContextInitialized();
        return new MlModelHandle(
            _mlContext!.RegressionTrainer.TrainFastTree(trainData, labelColumn, numberOfTrees, numberOfLeaves));
    }

    /// <summary>
    /// 训练 K-Means 聚类模型
    /// </summary>
    public static MlModelHandle TrainKMeans(IDataView trainData, int numberOfClusters = 3)
    {
        EnsureMlContextInitialized();
        return new MlModelHandle(_mlContext!.ClusteringTrainer.TrainKMeans(trainData, numberOfClusters));
    }

    /// <summary>
    /// 评估二分类模型
    /// </summary>
    public static Dictionary<object, object?> EvaluateBinaryClassification(object model, IDataView testData,
        string labelColumn = "Label")
    {
        EnsureMlContextInitialized();
        var transformer = UnwrapModel(model, nameof(EvaluateBinaryClassification));
        var metrics = _mlContext!.ClassificationTrainer.EvaluateBinaryClassification(transformer, testData, labelColumn);

        return new Dictionary<object, object?>
        {
            ["Accuracy"] = metrics.Accuracy,
            ["AreaUnderRocCurve"] = metrics.AreaUnderRocCurve,
            ["F1Score"] = metrics.F1Score,
            ["PositivePrecision"] = metrics.PositivePrecision,
            ["PositiveRecall"] = metrics.PositiveRecall,
            ["NegativePrecision"] = metrics.NegativePrecision,
            ["NegativeRecall"] = metrics.NegativeRecall
        };
    }

    /// <summary>
    /// 评估回归模型
    /// </summary>
    public static Dictionary<object, object?> EvaluateRegression(object model, IDataView testData,
        string labelColumn = "Label")
    {
        EnsureMlContextInitialized();
        var transformer = UnwrapModel(model, nameof(EvaluateRegression));
        var metrics = _mlContext!.RegressionTrainer.Evaluate(transformer, testData, labelColumn);

        return new Dictionary<object, object?>
        {
            ["MeanAbsoluteError"] = metrics.MeanAbsoluteError,
            ["MeanSquaredError"] = metrics.MeanSquaredError,
            ["RootMeanSquaredError"] = metrics.RootMeanSquaredError,
            ["RSquared"] = metrics.RSquared
        };
    }

    /// <summary>
    /// 评估聚类模型
    /// </summary>
    public static Dictionary<object, object?> EvaluateClustering(object model, IDataView testData)
    {
        EnsureMlContextInitialized();
        var transformer = UnwrapModel(model, nameof(EvaluateClustering));
        var metrics = _mlContext!.ClusteringTrainer.Evaluate(transformer, testData);

        return new(new Dictionary<object, object?>
        {
            ["AverageDistance"] = metrics.AverageDistance,
            ["DaviesBouldinIndex"] = metrics.DaviesBouldinIndex
        });
    }

    /// <summary>
    /// 保存模型到文件。data 用于提供输入 schema（通常是加载或拆分得到的 IDataView）。
    /// </summary>
    public static void SaveModel(object model, IDataView data, string filePath)
    {
        EnsureMlContextInitialized();
        var transformer = UnwrapModel(model, nameof(SaveModel));
        _mlContext!.ModelPredictor.SaveModel(transformer, data.Schema, filePath);
    }

    /// <summary>
    /// 从文件加载模型
    /// </summary>
    public static MlModelHandle LoadModel(string filePath)
    {
        EnsureMlContextInitialized();
        var (model, _) = _mlContext!.ModelPredictor.LoadModel(filePath);
        return new MlModelHandle(model);
    }

    /// <summary>
    /// 把二分类标签列规范化为 Boolean。
    /// </summary>
    /// <remarks>
    /// CSV 加载器把标签列读成 <c>Single</c>，而 ML.NET 二分类训练器要求 <c>Boolean</c>，
    /// 二者直接相遇会报 <c>Schema mismatch for label column</c>。这里在绑定层统一口径：
    /// Boolean 原样通过；数值按「非零即真」、文本按 <c>"true"</c>/<c>"false"</c> 解析转换，
    /// 其他类型与缺失列给出语言可捕获的 <see cref="ArgumentException"/>。
    /// </remarks>
    private static IDataView NormalizeClassificationLabel(IDataView data, string labelColumn, string methodName)
    {
        ArgumentNullException.ThrowIfNull(data, nameof(data));

        if (string.IsNullOrWhiteSpace(labelColumn))
            throw new ArgumentException($"{methodName} 的 labelColumn 不能为空", nameof(labelColumn));

        var column = data.Schema.GetColumnOrNull(labelColumn);
        if (column is null)
            throw new ArgumentException(
                $"{methodName} 在训练数据里找不到标签列 '{labelColumn}'", nameof(labelColumn));

        var columnType = column.Value.Type;
        if (columnType.RawType == typeof(bool))
            return data;

        if (columnType is not NumberDataViewType && columnType is not TextDataViewType)
            throw new ArgumentException(
                $"{methodName} 的标签列 '{labelColumn}' 类型为 {columnType}，无法按布尔语义规范化；" +
                "请使用 0/1 数值标签或 \"true\"/\"false\" 文本标签", nameof(labelColumn));

        var converter = _mlContext!.Context.Transforms.Conversion.ConvertType(
            labelColumn, labelColumn, DataKind.Boolean);

        return converter.Fit(data).Transform(data);
    }

    /// <summary>
    /// 取出训练方法返回的模型本体；同时兼容宿主 C# 直接传入 <see cref="ITransformer"/> 的用法。
    /// </summary>
    private static ITransformer UnwrapModel(object? model, string methodName)
    {
        if (model is MlModelHandle handle)
            return handle.Model;

        if (model is ITransformer transformer)
            return transformer;

        throw new ArgumentException(
            $"{methodName} 的 model 参数必须是训练方法返回的模型句柄，实际为 " +
            (model is null ? "null" : model.GetType().FullName), nameof(model));
    }

    private static void EnsureMlContextInitialized()
    {
        if (_mlContext == null)
        {
            throw new InvalidOperationException("ML Context 未初始化，请先调用 InitMLContext()");
        }
    }
}