using System.IO.Compression;
using System.Text.Json;
using Tracepad.Theme.Mcu;

namespace Tracepad.Tests.Theme;

public sealed class McuGoldenTests
{
    private static readonly JsonElement Golden = Load();

    private static JsonElement Load()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "mcu-golden.json.gz");
        using var gz = new GZipStream(File.OpenRead(path), CompressionMode.Decompress);
        return JsonDocument.Parse(gz).RootElement.Clone();
    }

    private static uint Hex(string s) => 0xFF000000u | Convert.ToUInt32(s.TrimStart('#'), 16);

    private static readonly Dictionary<string, DynamicColor> RolesByJsName = MaterialDynamicColors.All
        .ToDictionary(c => ToCamel(c.Name));

    private static string ToCamel(string snake)
    {
        var parts = snake.Split('_');
        return parts[0] + string.Concat(parts.Skip(1).Select(p => char.ToUpperInvariant(p[0]) + p[1..]));
    }

    [Fact]
    public void EverySchemeRoleMatchesTheReferenceImplementation()
    {
        var roles = Golden.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToArray();
        var mismatches = new List<string>();
        var checkedCount = 0;
        foreach (var row in Golden.GetProperty("schemes").EnumerateArray())
        {
            var seed = row[0].GetString()!;
            var variant = Enum.Parse<Variant>(row[1].GetString()!);
            var dark = row[2].GetBoolean();
            var contrast = row[3].GetDouble();
            var expected = row[4].GetString()!;
            var scheme = new DynamicScheme(Hct.FromInt(Hex(seed)), variant, dark, contrast);
            for (var i = 0; i < roles.Length; i++)
            {
                var want = Convert.ToUInt32(expected.Substring(i * 8, 8), 16);
                var got = RolesByJsName[roles[i]].GetArgb(scheme);
                checkedCount++;
                if (want != got)
                {
                    mismatches.Add($"{seed} {variant} dark={dark} c={contrast} {roles[i]}: want {want:X8} got {got:X8}");
                }
            }
        }

        Assert.True(checkedCount > 50_000);
        Assert.True(mismatches.Count == 0, string.Join('\n', mismatches.Take(20)) + $"\n({mismatches.Count} total)");
    }

    [Fact]
    public void TonalPalettesMatchTheReferenceImplementation()
    {
        int[] tones = [0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 95, 99, 100];
        foreach (var row in Golden.GetProperty("palettes").EnumerateArray())
        {
            var palette = TonalPalette.FromInt(Hex(row[0].GetString()!));
            var expected = row[1].GetString()!;
            for (var i = 0; i < tones.Length; i++)
            {
                Assert.Equal(Convert.ToUInt32(expected.Substring(i * 8, 8), 16), palette.Tone(tones[i]));
            }
        }
    }

    [Fact]
    public void HarmonizeMatchesTheReferenceImplementation()
    {
        foreach (var row in Golden.GetProperty("harmonize").EnumerateArray())
        {
            var seed = Hex(row[0].GetString()!);
            Assert.Equal(Convert.ToUInt32(row[1].GetString()!, 16), Blend.Harmonize(0xFF16A34A, seed));
            Assert.Equal(Convert.ToUInt32(row[2].GetString()!, 16), Blend.Harmonize(0xFFD97706, seed));
        }
    }
}
