using Old8LangLib;

namespace Old8Lang.Tests.Libraries.Standard;

/// <summary>
/// CSV处理模块测试
/// </summary>
public class CsvTests
{
    [Fact]
    public void ParseCsvLine_SimpleLine_ReturnsArray()
    {
        // Arrange
        string csvLine = "Name,Age,City";
        
        // Act
        var result = Csv.ParseCsvLine(csvLine);
        
        // Assert
        Assert.NotNull(result);
        Assert.Equal(3, result.Length);
        Assert.Equal("Name", result[0]);
        Assert.Equal("Age", result[1]);
        Assert.Equal("City", result[2]);
    }

    [Fact]
    public void ParseCsvLine_LineWithQuotes_ReturnsArray()
    {
        // Arrange
        string csvLine = "John,\"Doe, Jr.\",30";
        
        // Act
        var result = Csv.ParseCsvLine(csvLine);
        
        // Assert
        Assert.NotNull(result);
        Assert.Equal(3, result.Length);
        Assert.Equal("John", result[0]);
        Assert.Equal("Doe, Jr.", result[1]);
        Assert.Equal("30", result[2]);
    }

    [Fact]
    public void FormatCsvLine_Array_ReturnsCsvLine()
    {
        // Arrange
        string[] values = ["Name", "Age", "City"];
        
        // Act
        var result = Csv.FormatCsvLine(values);
        
        // Assert
        Assert.NotNull(result);
        Assert.Equal("Name,Age,City", result);
    }

    [Fact]
    public void FormatCsvLine_ArrayWithSpecialChars_ReturnsQuotedLine()
    {
        // Arrange
        string[] values = ["John", "Doe, Jr.", "New York"];
        
        // Act
        var result = Csv.FormatCsvLine(values);
        
        // Assert
        Assert.NotNull(result);
        Assert.Equal("John,\"Doe, Jr.\",New York", result);
    }

    [Fact]
    public void ParseCsvContent_ValidCsv_ReturnsArray()
    {
        // Arrange
        string csvContent = "Name,Age\nJohn,30\nJane,25";
        
        // Act
        var result = Csv.ParseCsvContent(csvContent, true);
        
        // Assert
        Assert.NotNull(result);
        Assert.Equal(2, result.Length);
        Assert.Equal(2, result[0].Length);
        Assert.Equal("John", result[0][0]);
        Assert.Equal("30", result[0][1]);
        Assert.Equal("Jane", result[1][0]);
        Assert.Equal("25", result[1][1]);
    }

    [Fact]
    public void ParseCsvContent_EmptyCsv_ReturnsEmptyArray()
    {
        // Arrange
        string csvContent = string.Empty;
        
        // Act
        var result = Csv.ParseCsvContent(csvContent);
        
        // Assert
        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public void ParseCsvLine_EmptyLine_ReturnsEmptyArray()
    {
        // Arrange
        string csvLine = string.Empty;
        
        // Act
        var result = Csv.ParseCsvLine(csvLine);
        
        // Assert
        Assert.NotNull(result);
        Assert.Empty(result);
    }

    [Fact]
    public void WriteCsv_WithLanguageShapedRows_WritesScalarCells()
    {
        // Arrange：模拟语言二维列表（List<object> + 嵌套 List<object>）
        var file = Path.GetTempFileName();
        var rows = new List<object?>
        {
            new List<object?> { "a", 2, true },
            new List<object?> { null, 'x', 1.5 }
        };

        try
        {
            // Act
            Csv.WriteCsv(file, rows, ["c1", "c2", "c3"]);

            // Assert
            Assert.Equal(["c1,c2,c3", "a,2,true", ",x,1.5"], File.ReadAllLines(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void WriteCsvFromDictionary_WithLanguageShapedRows_WritesKeyedCells()
    {
        // Arrange：模拟语言字典列表（List<object> 的元素是 Dictionary<object, object>）
        var file = Path.GetTempFileName();
        var data = new List<object?>
        {
            new Dictionary<object, object> { ["h1"] = "a", ["h2"] = 2 },
            new Dictionary<object, object> { ["h1"] = "c" }
        };

        try
        {
            // Act
            Csv.WriteCsvFromDictionary(file, data);

            // Assert
            var back = Csv.ReadCsvAsDictionary(file);
            Assert.Equal(2, back.Count);
            Assert.Equal("a", back[0]["h1"]);
            Assert.Equal("2", back[0]["h2"]);
            Assert.Equal("c", back[1]["h1"]);
            Assert.Equal(string.Empty, back[1]["h2"]);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void WriteCsvFromDictionary_EmptyList_WritesEmptyFile()
    {
        var file = Path.GetTempFileName();
        try
        {
            Csv.WriteCsvFromDictionary(file, new List<object?>());

            Assert.Equal(string.Empty, File.ReadAllText(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void WriteCsv_NestedCellOrNonList_ThrowsArgumentException()
    {
        var file = Path.GetTempFileName();
        try
        {
            var nestedCell = new List<object?> { new List<object?> { new List<object?> { "x" } } };
            Assert.Throws<ArgumentException>(() => Csv.WriteCsv(file, nestedCell));
            Assert.Throws<ArgumentException>(() => Csv.WriteCsv(file, "not-a-table"));
            Assert.Throws<ArgumentException>(() =>
                Csv.WriteCsvFromDictionary(file, new List<object?> { "not-a-dictionary" }));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
