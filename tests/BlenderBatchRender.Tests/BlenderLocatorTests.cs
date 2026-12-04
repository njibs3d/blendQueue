using BlenderBatchRender.Core.Services;
using Xunit;

namespace BlenderBatchRender.Tests;

public class BlenderLocatorTests
{
    [Fact]
    public void NormalizeAndSort_OrdersByNewestBlenderVersionDescendingAndDeduplicates()
    {
        var candidates = new[]
        {
            (@"C:\Program Files\Blender Foundation\Blender 3.6\blender.exe", "Program Files"),
            (@"C:\Program Files\Blender Foundation\Blender 4.3\blender.exe", "Program Files"),
            (@"C:\Program Files\Blender Foundation\Blender 4.2\blender.exe", "Program Files"),
            (@"c:\program files\blender foundation\blender 4.3\blender.exe", "PATH"),
            (@"C:\Program Files (x86)\Steam\steamapps\common\Blender\blender.exe", "Steam")
        };

        var results = BlenderLocator.NormalizeAndSort(candidates);

        Assert.Equal(4, results.Count);
        Assert.Equal("Blender 4.3", results[0].VersionLabel);
        Assert.Equal("Blender 4.2", results[1].VersionLabel);
        Assert.Equal("Blender 3.6", results[2].VersionLabel);
        Assert.Contains("Blender", results[3].VersionLabel);
    }

    [Fact]
    public void NormalizeAndSort_DisambiguatesDuplicateVersionLabelsAndCustomPaths()
    {
        var candidates = new[]
        {
            (@"C:\Program Files\Blender Foundation\Blender 4.5\blender.exe", "Program Files", false),
            (@"N:\APP\Blender 4.5\blender.exe", "Custom", true),
            (@"N:\APP\Blender\blender.exe", "Custom", true)
        };

        var results = BlenderLocator.NormalizeAndSort(candidates, probeBinaryVersion: false);

        Assert.Equal(3, results.Count);
        Assert.Equal(2, results.Count(r => r.VersionLabel.StartsWith("Blender 4.5 (")));
        Assert.NotEqual(results[0].VersionLabel, results[1].VersionLabel);
        Assert.Contains("Blender", results[2].VersionLabel);
        Assert.True(results[2].IsCustom);
    }

    [Fact]
    public void ExtractBlendFiles_RecursivelyFindsBlendsAndIgnoresBackupFiles()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "BlenderLocatorTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var subDir = Path.Combine(tempDir, "nested");
        Directory.CreateDirectory(subDir);

        try
        {
            var a = Path.Combine(tempDir, "scene_a.blend");
            var b = Path.Combine(subDir, "scene_b.BLEND");
            var backup = Path.Combine(tempDir, "scene_a.blend1");
            var txt = Path.Combine(tempDir, "readme.txt");

            File.WriteAllText(a, "");
            File.WriteAllText(b, "");
            File.WriteAllText(backup, "");
            File.WriteAllText(txt, "");

            var extracted = BlenderLocator.ExtractBlendFiles([tempDir, a, txt]);

            Assert.Equal(2, extracted.Count);
            Assert.Contains(a, extracted);
            Assert.Contains(b, extracted);
            Assert.DoesNotContain(backup, extracted);
            Assert.DoesNotContain(txt, extracted);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
