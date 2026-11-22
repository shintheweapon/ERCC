using System.Numerics;
using ERConventionChecker.Core.Fixes;
using SoulsFormats;
using Xunit;
using static ERConventionChecker.Tests.FixTests;

namespace ERConventionChecker.Tests;

/// <summary>
/// The second tangent under the three options: always copy (the default), copy where it matched, and leave. A mesh
/// "keeps a copy" when its second tangent mostly points the same way as its first.
/// </summary>
public class SecondTangentTests
{
    static readonly Vector4 Differing = new(0.25f, 0.5f, 0.75f, 1);

    static MeshFixOutcome Fix(string checkId, FLVER2 flver, FixOptions? options = null) =>
        Assert.Single(FixRegistry.Apply(flver, new[] { (0, checkId) }, options));

    static FixOptions With(SecondTangent second) => new(second);

    /// <summary>The quad with its second tangent a copy of the first, or <paramref name="second"/> when given.</summary>
    static FLVER2 Quad(Vector4 tangent, Vector4? second = null, string material = "P[X]_Fabric.matxml")
    {
        var flver = ToFlver(FLVER.LayoutType.Float4, true, CheckTests.Quad(material, tangent: tangent));
        if (second is { } s)
            foreach (var v in flver.Meshes[0].Vertices)
                v.Tangents[1] = s;
        return flver;
    }

    [Theory]
    [InlineData(SecondTangent.AlwaysCopy)]
    [InlineData(SecondTangent.CopyWhereMatched)]
    public void ACopiedSecondTangentFollowsTheRebuiltFirst(SecondTangent second)
    {
        var flver = Quad(new Vector4(1, 0, 0, -1));
        var outcome = Fix("tangent", flver, With(second));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(v.Tangents[0], v.Tangents[1]));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(new Vector4(0, 1, 0, 1), v.Tangents[1]));
        Assert.Equal(4, outcome.Numbers["second"]);
        Assert.Equal(0, outcome.Numbers["second_left"]);
    }

    [Fact]
    public void LeaveKeepsACopiedSecondTangentAsItWas()
    {
        var flver = Quad(new Vector4(1, 0, 0, -1));
        var before = Snapshot(flver);
        var outcome = Fix("tangent", flver, With(SecondTangent.Leave));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(new Vector4(1, 0, 0, -1), v.Tangents[1]));
        Assert.DoesNotContain(Changed(before, Snapshot(flver)), k => k.Contains(".t1."));
        Assert.Equal(0, outcome.Numbers["second"]);
    }

    [Fact]
    public void TheDefaultCopiesOverADifferingSecondTangent()
    {
        var flver = Quad(new Vector4(1, 0, 0, -1), Differing);
        var outcome = Fix("tangent", flver);
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(v.Tangents[0], v.Tangents[1]));
        Assert.Equal(4, outcome.Numbers["second"]);
        Assert.Equal(SecondTangent.AlwaysCopy, FixOptions.Default.SecondTangent);
    }

    [Fact]
    public void CopyWhereMatchedLeavesADifferingSecondTangentAndSaysSo()
    {
        var flver = Quad(new Vector4(1, 0, 0, -1), Differing);
        var outcome = Fix("tangent", flver, With(SecondTangent.CopyWhereMatched));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(Differing, v.Tangents[1]));
        Assert.Equal(0, outcome.Numbers["second"]);
        Assert.Equal(1, outcome.Numbers["second_left"]);
    }

    [Fact]
    public void LeaveKeepsADifferingSecondTangent()
    {
        var flver = Quad(new Vector4(1, 0, 0, -1), Differing);
        var outcome = Fix("tangent", flver, With(SecondTangent.Leave));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(Differing, v.Tangents[1]));
        Assert.Equal(0, outcome.Numbers["second_left"]);
    }

    [Theory]
    [InlineData(SecondTangent.AlwaysCopy, true)]
    [InlineData(SecondTangent.CopyWhereMatched, true)]
    [InlineData(SecondTangent.Leave, false)]
    public void TheSecondWFollowsTheWFixesOnACopy(SecondTangent second, bool follows)
    {
        // The W rule asks for +1 on this quad; a _cloth mesh asks for -1.
        var flver = Quad(new Vector4(0, 1, 0, -1));
        var outcome = Fix("w_rule", flver, With(second));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(follows ? 1f : -1f, v.Tangents[1].W));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(new Vector3(0, 1, 0), new Vector3(v.Tangents[1].X, v.Tangents[1].Y, v.Tangents[1].Z)));
        Assert.Equal(follows ? 4 : 0, outcome.Numbers["second"]);

        var cloth = Quad(new Vector4(0, 1, 0, 1), material: "P[X]_Cape_Cloth.matxml");
        Fix("cloth_w", cloth, With(second));
        Assert.All(cloth.Meshes[0].Vertices, v => Assert.Equal(follows ? -1f : 1f, v.Tangents[1].W));
    }

    [Fact]
    public void CopyWhereMatchedLeavesTheWOfADifferingSecondTangent()
    {
        var flver = Quad(new Vector4(0, 1, 0, -1), Differing with { W = -1 });
        Fix("w_rule", flver, With(SecondTangent.CopyWhereMatched));
        Assert.All(flver.Meshes[0].Vertices, v => Assert.Equal(-1f, v.Tangents[1].W));
    }

    [Fact]
    public void WithoutASecondTangentEveryOptionDoesWhatTheFixAloneDoes()
    {
        foreach (var id in new[] { "tangent", "w_rule", "cloth_w" })
        {
            var material = id == "cloth_w" ? "P[X]_Cape_Cloth.matxml" : "P[X]_Fabric.matxml";
            var tangent = id == "tangent" ? new Vector4(1, 0, 0, -1) : new Vector4(0, 1, 0, id == "cloth_w" ? 1 : -1);
            var results = Enum.GetValues<SecondTangent>().Select(second =>
            {
                var flver = ToFlver(FLVER.LayoutType.Float4, CheckTests.Quad(material, tangent: tangent));
                var outcome = Fix(id, flver, With(second));
                Assert.Equal(FixStatus.Changed, outcome.Status);
                Assert.Equal(0, outcome.Numbers["second"]);
                Assert.Equal(0, outcome.Numbers["second_left"]);
                return Snapshot(flver);
            }).ToList();
            Assert.All(results, r => Assert.Equal(results[0], r));
            Assert.DoesNotContain(results[0].Keys, k => k.Contains(".t1."));
        }
    }

    [Theory]
    [InlineData(SecondTangent.AlwaysCopy)]
    [InlineData(SecondTangent.CopyWhereMatched)]
    public void TheCopyOptionsChangeOnlyTheTangents(SecondTangent second)
    {
        var flver = Quad(new Vector4(1, 0, 0, -1));
        var before = Snapshot(flver);
        FixRegistry.Apply(flver, new[] { (0, "tangent"), (0, "w_rule") }, With(second));
        var changed = Changed(before, Snapshot(flver));
        Assert.Contains(changed, k => k.Contains(".t1."));
        Assert.All(changed, k => Assert.True(k.Contains(".t0.") || k.Contains(".t1."), k));
    }

    [Theory]
    [MemberData(nameof(TangentLayouts), MemberType = typeof(FixTests))]
    public void ACopiedSecondTangentWrittenAndReadBackEqualsTheFirstWithWPlusOrMinusOne(FLVER.LayoutType layout)
    {
        var quad = CheckTests.Quad(tangent: new Vector4(1, 0, 0, -1));
        var mirrored = quad with { Uvs = quad.Uvs.Select(uv => new Vector2(uv.X, 1 - uv.Y)).ToList() };
        var flver = ToFlver(layout, true, quad, mirrored);
        foreach (var v in flver.Meshes[1].Vertices)
            v.Tangents[1] = Differing;
        FixRegistry.Apply(flver, new[] { (0, "tangent"), (1, "tangent") });
        var bytes = flver.Write();
        var back = FLVER2.Read(bytes);
        Assert.All(back.Meshes.SelectMany(m => m.Vertices), v =>
        {
            Assert.Equal(2, v.Tangents.Count);
            Assert.Equal(v.Tangents[0], v.Tangents[1]);
            Assert.True(v.Tangents[1].W is 1f or -1f, $"W {v.Tangents[1].W}");
        });
        Assert.Equal(bytes, back.Write());
    }
}
