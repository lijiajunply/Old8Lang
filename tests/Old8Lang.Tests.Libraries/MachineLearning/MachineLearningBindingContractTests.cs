using Microsoft.ML;
using Old8Lang.MachineLearningLib;

namespace Old8Lang.Tests.Libraries;

/// <summary>
/// MachineLearning 模块绑定契约：分类标签规范化、模型句柄与错误实参诊断。
/// </summary>
/// <remarks>
/// <see cref="MachineLearningLibBinding"/> 持有进程级静态 ML 上下文，本类用例需要串行执行。
/// </remarks>
[Collection("Sequential")]
public class MachineLearningBindingContractTests
{
    [Fact]
    public void TrainLogisticRegression_NumericLabelFromCsv_NormalizesToBooleanAndEvaluates()
    {
        MachineLearningLibBinding.InitMlContext(0);
        var csvPath = WriteClassificationCsv();

        try
        {
            var data = (IDataView)MachineLearningLibBinding.LoadDataFromCsv(csvPath, true, ",");
            var parts = MachineLearningLibBinding.SplitData(data, 0.25);
            var train = (IDataView)parts[0]!;
            var test = (IDataView)parts[1]!;

            // CSV 标签列是 Single 的 0/1；绑定层应规范化为 Boolean 后训练成功。
            var model = MachineLearningLibBinding.TrainLogisticRegression(train, "Label");
            Assert.IsType<MlModelHandle>(model);

            var metrics = MachineLearningLibBinding.EvaluateBinaryClassification(model, test, "Label");
            var accuracy = Convert.ToDouble(metrics["Accuracy"]);
            Assert.InRange(accuracy, 0.0, 1.0);
        }
        finally
        {
            File.Delete(csvPath);
        }
    }

    [Fact]
    public void TrainLogisticRegression_TextLabel_ParsesTrueFalse()
    {
        MachineLearningLibBinding.InitMlContext(0);
        var context = new MLContext(seed: 0);
        var rows = new List<TextLabelRow>();
        for (int i = 0; i < 40; i++)
        {
            var positive = i % 2 == 0;
            rows.Add(new TextLabelRow
            {
                Feature1 = positive ? 8f : 1f,
                Feature2 = positive ? 7f : 2f,
                Feature3 = positive ? 9f : 1.5f,
                Feature4 = positive ? 6f : 2.5f,
                Label = positive ? "true" : "false"
            });
        }

        var data = context.Data.LoadFromEnumerable(rows);
        Assert.IsType<Microsoft.ML.Data.TextDataViewType>(data.Schema.GetColumnOrNull("Label")!.Value.Type);

        var model = MachineLearningLibBinding.TrainLogisticRegression(data, "Label");

        Assert.IsType<MlModelHandle>(model);
    }

    [Fact]
    public void TrainLogisticRegression_MissingLabelColumn_ThrowsArgumentError()
    {
        MachineLearningLibBinding.InitMlContext(0);
        var context = new MLContext(seed: 0);
        var data = context.Data.LoadFromEnumerable(new[]
        {
            new TextLabelRow { Feature1 = 1f, Label = "true" }
        });

        var ex = Assert.Throws<ArgumentException>(
            () => MachineLearningLibBinding.TrainLogisticRegression(data, "MissingLabel"));
        Assert.Contains("找不到标签列", ex.Message);
    }

    [Fact]
    public void EvaluateRegression_LanguageListInsteadOfHandle_ThrowsArgumentError()
    {
        MachineLearningLibBinding.InitMlContext(0);
        var context = new MLContext(seed: 0);
        var data = context.Data.LoadFromEnumerable(new[]
        {
            new TextLabelRow { Feature1 = 1f, Label = "true" }
        });

        var ex = Assert.Throws<ArgumentException>(
            () => MachineLearningLibBinding.EvaluateRegression(new List<object?> { 1, 2, 3 }, data, "Label"));
        Assert.Contains("模型句柄", ex.Message);
    }

    [Fact]
    public void TrainedHandles_AreNotEnumeratedAsCollections()
    {
        MachineLearningLibBinding.InitMlContext(0);
        var context = new MLContext(seed: 0);
        var rows = Enumerable.Range(0, 20)
            .Select(i => new TextLabelRow { Feature1 = i, Feature2 = i + 1, Label = i % 2 == 0 ? "true" : "false" })
            .ToList();
        var data = context.Data.LoadFromEnumerable(rows);

        var classification = MachineLearningLibBinding.TrainLogisticRegression(data, "Label");
        var clustering = MachineLearningLibBinding.TrainKMeans(data, 2);

        // TransformerChain 本身实现 IEnumerable；句柄必须不暴露集合语义，否则语言侧会退化成列表。
        Assert.IsNotAssignableFrom<System.Collections.IEnumerable>(classification);
        Assert.IsNotAssignableFrom<System.Collections.IEnumerable>(clustering);
    }

    private static string WriteClassificationCsv()
    {
        var path = Path.Combine(Path.GetTempPath(), $"old8_ml_b41_{Guid.NewGuid():N}.csv");
        var random = new Random(7);
        using var writer = new StreamWriter(path);
        writer.WriteLine("Feature1,Feature2,Feature3,Feature4,Label");
        for (int i = 0; i < 60; i++)
        {
            float a = (float)(random.NextDouble() * 10);
            float b = (float)(random.NextDouble() * 10);
            float c = (float)(random.NextDouble() * 10);
            float d = (float)(random.NextDouble() * 10);
            var label = a + b > 10 ? 1 : 0;
            writer.WriteLine($"{a:F3},{b:F3},{c:F3},{d:F3},{label}");
        }

        writer.Flush();
        return path;
    }

    private sealed class TextLabelRow
    {
        public float Feature1 { get; set; }
        public float Feature2 { get; set; }
        public float Feature3 { get; set; }
        public float Feature4 { get; set; }
        public string Label { get; set; } = "";
    }
}
