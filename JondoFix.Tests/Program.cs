using JondoFix;
using UnityEngine;
using NativeStubs;
using Il2CppCore.Features.Fight.FightStates.State;

BellauraRefresh.Install();
var tests = new (string Name, Action Run)[]
{
    ("A stationary actor redraws the replacement snapshot after a size-only spell", () =>
    {
        var r = Scene(); var old = Add(r);
        var current = Replace(r, forced: 3);
        Tick(10); Tick(12);
        Equal(1, r.Draws.Count); Same(current, r.Draws[0].Info);
        Equal(0, old.m_forcedShape); Equal(3, r.Draws[0].Info.m_forcedShape);
    }),
    ("A replaced buff is redrawn even if its geometry is unchanged", () =>
    {
        var r = Scene(); Add(r); var current = Replace(r);
        current.buffIds = [new() { baseId = 19, scope = 2 }];
        Tick(10); Tick(12); Same(current, r.Draws.Single().Info);
    }),
    ("Several updates coalesce into the newest snapshot without delaying the deadline", () =>
    {
        var r = Scene(); Add(r); Replace(r, forced: 1); Tick(10);
        var newest = Replace(r, forced: 3); Tick(12);
        Same(newest, r.Draws.Single().Info);
        for (int frame=14; frame<40; frame+=2) Tick(frame);
        Equal(1, r.Draws.Count);
    }),
    ("A change reverted before drawing does not create an obsolete aura", () =>
    {
        var r = Scene(); Add(r); Replace(r, forced: 3); Tick(10);
        Replace(r); Tick(12); Equal(0, r.Draws.Count);
    }),
    ("A naturally occurring redraw cancels the queued duplicate", () =>
    {
        var r = Scene(); Add(r); var current = Replace(r, offset: 1); Tick(10);
        r.bjaa(101, current); r.Draws.Clear(); Tick(12); Tick(14);
        Equal(0, r.Draws.Count);
    }),
    ("A second caster's aura is isolated on the same actor", () =>
    {
        var r = Scene(); Add(r, caster: 101); Add(r, caster: 202);
        Replace(r, caster: 101, offset: 1); Tick(10); Tick(12);
        Equal(101L, r.Draws.Single().Info.casterId);
    }),
    ("Removed halos are forgotten and never replayed from the old copy", () =>
    {
        var r = Scene(); Add(r); var current = Replace(r, forced: 3); Tick(10);
        r.State.Halos.Clear(); Tick(12);
        r.State.Halos[(101,14,101)] = current; Tick(14); Tick(16);
        Equal(0, r.Draws.Count);
    }),
    ("Scene reset cancels pending work even while the old state is still reachable", () =>
    {
        var r = Scene(); Add(r); Replace(r, offset: 1); Tick(10);
        r.Reset(); Tick(12); Tick(14); Equal(0, r.Draws.Count);
    }),
    ("Reset only forgets the renderer that owns the scene", () =>
    {
        var a = Scene(); var b = new Renderer(); Add(a); Add(b);
        Replace(a, offset: 1); Replace(b, offset: 1); Tick(10);
        a.Reset(); Tick(12); Equal(0, a.Draws.Count); Equal(1, b.Draws.Count);
    }),
    ("Unrelated class halos are not tracked", () =>
    {
        var r = Scene(); Add(r, halo: 99); Replace(r, halo: 99, offset: 1);
        Tick(10); Tick(12); Equal(0, r.Draws.Count);
    }),
    ("Status and base-shape changes invalidate the visual stamp", () =>
    {
        var r = Scene(); Add(r); var current=Replace(r); current.m_status=4;
        Tick(10); Tick(12); Equal(1, r.Draws.Count);
        current=Replace(r); current.m_status=4; current.m_shapes=[789];
        Tick(14); Tick(16); Equal(2, r.Draws.Count);
    }),
    ("A new snapshot with identical contents does not redraw continuously", () =>
    {
        var r = Scene(); Add(r);
        for (int frame=10; frame<40; frame+=2) { Replace(r); Tick(frame); }
        Equal(0, r.Draws.Count);
    }),
    ("Invalid native contexts do not prevent another renderer's refresh", () =>
    {
        var a = Scene(); var b = new Renderer(); Add(a); Add(b);
        a.BrokenReader=true; Replace(b, offset: 1); Tick(10); Tick(12);
        Equal(0, a.Draws.Count); Equal(1, b.Draws.Count);
    }),
    ("Tracking is bounded to 64 contexts", () =>
    {
        Scene(); var renderers = Enumerable.Range(0,65).Select(_ => new Renderer()).ToArray();
        foreach (var r in renderers) { Add(r); Replace(r, offset: 1); }
        Tick(10); Tick(12); Equal(64, renderers.Sum(r => r.Draws.Count));
    }),
    ("Halos without live buff IDs cannot resurrect a mark", () =>
    {
        var r=Scene(); Add(r); var current=Replace(r, forced:3); current.buffIds=[];
        Tick(10); Tick(12); Equal(0,r.Draws.Count);
    }),
    ("Turning local mode off clears pending work", () =>
    {
        var r=Scene(); Add(r); Replace(r, forced:3); Tick(10);
        JondoFixMod.UseLocalRedirect=false; Tick(11);
        JondoFixMod.UseLocalRedirect=true; Tick(12); Tick(14); Equal(0,r.Draws.Count);
    })
};
int failures=0;
foreach (var test in tests)
{
    try { test.Run(); Console.WriteLine("PASS "+test.Name); }
    catch (Exception exception) { failures++; Console.WriteLine("FAIL "+test.Name+": "+exception); }
}
Console.WriteLine($"{tests.Length-failures}/{tests.Length} regression scenarios passed.");
return failures == 0 ? 0 : 1;

static Renderer Scene()
{
    JondoFixMod.UseLocalRedirect=false; Tick(0);
    JondoFixMod.UseLocalRedirect=true;
    var renderer=new Renderer(); renderer.Reset(); return renderer;
}
static EntityHaloInfo Add(Renderer renderer,long actor=101,int halo=14,long caster=101)
{
    var info=Replace(renderer,actor,halo,caster); renderer.bjaa(actor,info);
    renderer.Draws.Clear(); return info;
}
static EntityHaloInfo Replace(Renderer renderer,long actor=101,int halo=14,long caster=101,int forced=0,int offset=0)
{
    var info=new EntityHaloInfo {haloId=halo,casterId=caster,m_forcedShape=forced,m_shapeOffset=offset};
    renderer.State.Halos[(actor,halo,caster)]=info; return info;
}
static void Tick(int frame) { Time.frameCount=frame; BellauraRefresh.Tick(); }
static void Equal<T>(T expected,T actual)
{ if (!Equals(expected,actual)) throw new Exception($"Expected {expected}, got {actual}"); }
static void Same(object expected,object actual)
{ if (!ReferenceEquals(expected,actual)) throw new Exception("The stale snapshot was used"); }
