#Requires -Version 7.0
param([string]$GameManaged)
$ErrorActionPreference = 'Stop'

if (-not $GameManaged) {
    $install = $env:CSII_INSTALLATIONPATH
    if (-not $install) { $install = [Environment]::GetEnvironmentVariable('CSII_INSTALLATIONPATH', 'User') }
    if (-not $install) { throw 'Informe -GameManaged com a pasta Cities2_Data\Managed.' }
    $GameManaged = Join-Path $install 'Cities2_Data\Managed'
}

# Compile the pure geometry class directly from the mod. No game world, build or deployment.
$references = @("$GameManaged\Unity.Mathematics.dll", "$GameManaged\Colossal.Mathematics.dll")
foreach ($library in $references) { [void][Reflection.Assembly]::LoadFrom($library) }
$references += "$PSHOME\ref\mscorlib.dll"
$source = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '..\src\CrossingGeometry.cs')
$start = $source.IndexOf('internal static class CrossingGeometry', [StringComparison]::Ordinal)
if ($start -lt 0) { throw 'Classe CrossingGeometry não encontrada.' }
$geometry = "using Colossal.Mathematics; using Unity.Mathematics; namespace BakaDontJaywalk {`n" + $source.Substring($start)

$tests = @'
namespace BakaDontJaywalk
{
    public static class GeometryTests
    {
        private static Bezier4x3 Line(float3 a, float3 b) =>
            new Bezier4x3(a, math.lerp(a, b, 1f / 3f), math.lerp(a, b, 2f / 3f), b);

        public static int Run()
        {
            int count = 0;
            void Check(string description, bool condition)
            {
                if (!condition) throw new System.Exception(description);
                count++;
            }

            var road = Line(new float3(-10, 0, 0), new float3(10, 0, 0));
            var south = new float3(0, 0, -8);
            var north = new float3(0, 0, 8);
            var link = Line(south, north);
            Check("Direct crossing", CrossingGeometry.CrossesRoad(link, road));
            Check("Both directions reversed", CrossingGeometry.CrossesRoad(MathUtils.Invert(link), MathUtils.Invert(road)));
            Check("Beyond end of road", !CrossingGeometry.CrossesRoad(link + new float3(11, 0, 0), road));
            Check("Before start of road", !CrossingGeometry.CrossesRoad(link + new float3(-11, 0, 0), road));
            Check("Along the road", !CrossingGeometry.CrossesRoad(road, road));
            Check("Zero length", !CrossingGeometry.CrossesRoad(Line(default, default), road));
            Check("Both ends on same side", !CrossingGeometry.CrossesRoad(Line(south, south * 0.5f), road));
            Check("Footbridge", !CrossingGeometry.CrossesRoad(link + new float3(0, 5, 0), road));
            Check("Underpass", !CrossingGeometry.CrossesRoad(link + new float3(0, -4, 0), road));
            Check("Height threshold", !CrossingGeometry.CrossesRoad(link + new float3(0, 2.5f, 0), road));

            // At z=0 the first ramp is 3.6 m above the road, the second only 0.8 m.
            Check("High at hit, low at midpoint", !CrossingGeometry.CrossesRoad(
                Line(new float3(0, 4, -1), new float3(0, 0, 9)), road));
            Check("Low at hit, high at midpoint", CrossingGeometry.CrossesRoad(
                Line(new float3(0, 0, -1), new float3(0, 8, 9)), road));
            var bend = new Bezier4x3(road.a, new float3(-5, 0, 8), new float3(5, 0, 8), road.d);
            Check("Curved road", CrossingGeometry.CrossesRoad(Line(new float3(0, 0, 3), north), bend));
            Check("Link crosses chord but misses curve", !CrossingGeometry.CrossesRoad(Line(south, north * 0.5f), bend));
            // Axis-aligned links should work even when the hit is between subdivision points.
            for (int i = 1; i <= 300; i++)
            {
                float x = -9f + i * 0.06f;
                var sample = Line(new float3(x, 0, -8), new float3(x, 0, 1f + i * 0.1f));
                Check("Axis-aligned link " + i, CrossingGeometry.CrossesRoad(sample, road));
                Check("Reversed link " + i, CrossingGeometry.CrossesRoad(MathUtils.Invert(sample), road));
                Check("Reversed road " + i, CrossingGeometry.CrossesRoad(sample, MathUtils.Invert(road)));
            }

            var half = Line(south, default);
            var peer = Line(default, north);
            Check("Dead end", !CrossingGeometry.CrossesRoad(half, road));
            Check("Median joint", CrossingGeometry.AtMedian(half.d, road));
            Check("Elevated joint", !CrossingGeometry.AtMedian(new float3(0, 3, 0), road));
            Check("Connected halves", CrossingGeometry.CrossesMedian(half, false, peer, true, road));
            Check("Reversed halves", CrossingGeometry.CrossesMedian(MathUtils.Invert(half), true, MathUtils.Invert(peer), false, road));
            Check("Return to same sidewalk", !CrossingGeometry.CrossesMedian(half, false, MathUtils.Invert(half), true, road));
            Check("Geometric gap", !CrossingGeometry.CrossesMedian(half, false, Line(new float3(0, 0, 1), north), true, road));
            var shifted = new float3(0, 0, 0.2f);
            Check("Joint just off centre", CrossingGeometry.CrossesMedian(Line(south, shifted), false, Line(shifted, north), true, road));
            return count;
        }
    }
}
'@
Add-Type -TypeDefinition ($geometry + "`n" + $tests) -ReferencedAssemblies $references
$count = [BakaDontJaywalk.GeometryTests]::Run()
Write-Output "$count testes de geometria passaram."
