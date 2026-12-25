using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Old8Lang.Testing;

/// <summary>
/// 写出 CI 报告：先写临时文件再改名，读取方不会看到写了一半的内容
/// </summary>
internal static class XmlReportFile
{
    public static void Write(string path, XDocument document)
    {
        var fullPath = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
        var temporaryPath = $"{fullPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var writer = XmlWriter.Create(temporaryPath, new XmlWriterSettings
                   {
                       Encoding = new UTF8Encoding(false),
                       Indent = true
                   }))
            {
                document.Save(writer);
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
