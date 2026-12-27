using System;
using System.Collections.Generic;
using System.IO;
using MelonLoader;
using UnityEngine;
using Il2CppCore.Rendering.Entity.Sprites;
using Obj = UnityEngine.Object;

namespace JondoFix
{
    // Use the original Flash clip's point of registration. Keep the client's
    // actor, movement, animations, hit target, shadow ordering and visibility.
    internal static class OsatopiaFrames
    {
#if JONDO_CLIENT_DECEMBER
        internal static void Tick() { }
#else
        private static readonly string Root = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_FRAMES");
        private static readonly HashSet<uint> Models = new() {
            6912,7598,7604,7605,7606,7607,7610,7654,7655,7656,7657,7660,7661,7662,7663,7668
        };
        private static readonly Dictionary<int, Actor> Active = new();
        private static readonly HashSet<int> Seen = new();
        private static readonly List<int> Lost = new();
        private static readonly Dictionary<string,int> Lengths = new();
        private static int errors;
        private static float nextScan;
        private static readonly bool Trace = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_TRACE") == "1";

        private static int Frames(string folder)
        {
            if (Lengths.TryGetValue(folder, out var n)) return n;
            n = 0;
            while (n < 250 && File.Exists(Path.Combine(folder,(n+1)+".png"))) n++;
            Lengths[folder] = n;
            return n;
        }

        private sealed class Actor
        {
            internal EntitySprite Source;
            internal MeshRenderer Original;
            internal SpriteRenderer Render;
            internal Texture2D Texture;
            internal Sprite Sprite;
            internal Material Material;
            internal uint Model;
            internal bool OldHidden;
            private string clip,previous;
            private float since;
            private Vector3 last;
            private int moving;
            private string basePath;
            internal Actor(EntitySprite source, uint model)
            {
                Model=model; Source=source; Original=source.GetComponent<MeshRenderer>();
                OldHidden=Original.forceRenderingOff;
                last=source.transform.position;
                basePath=Path.Combine(Root,model.ToString());
                var holder=new GameObject("osatopia_flash_" + model);
                holder.transform.SetParent(source.transform,false);
                Render=holder.AddComponent<SpriteRenderer>();
                Material=Render.material;
                Texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                Texture.wrapMode=TextureWrapMode.Clamp;
                Texture.filterMode=FilterMode.Bilinear;
            }
            internal void Release()
            {
                if (Original!=null) Original.forceRenderingOff=OldHidden;
                if (Render!=null) Obj.Destroy(Render.gameObject);
                if (Sprite!=null) Obj.Destroy(Sprite);
                if (Texture!=null) Obj.Destroy(Texture);
                if (Material!=null) Obj.Destroy(Material);
            }
            private void Frame(string path)
            {
                if (path==previous) return;
                if (!ImageConversion.LoadImage(Texture,File.ReadAllBytes(path),false) ||
                    Texture.width!=512 || Texture.height!=512) throw new InvalidDataException(path);
                if (Sprite==null)
                {
                    Sprite=Sprite.Create(Texture,new Rect(0,0,512,512),new Vector2(0.5f,72f/256f),
                        2f,0,SpriteMeshType.FullRect);
                    Render.sprite=Sprite;
                }
                previous=path;
            }
            internal void Follow()
            {
                var animator=Source.dghn.dgdb;
                var state=animator.dgvb;
                int dir=(int)animator.dgvd;
                var a=state?.dgto ?? "";
                string action="Statique";
                if (a.Contains("Mort") || a.Contains("Death")) action="Mort";
                else if (a.Contains("Hit")) action="Hit";
                else if (a.Contains("Attaque") || a.Contains("Cast") || a.Contains("Sort")) action=a.Contains("Attaque1")?"Attaque1":"Attaque0";
                else if (a.Contains("Course")) action="Course";
                else if (a.Contains("Marche")) action="Marche";
                var position=Source.transform.position;
                if ((last-position).sqrMagnitude>0.001f) moving=3;
                else if (moving>0) moving--;
                last=position;
                if (moving>0 && action=="Statique") action="Marche";
                string direction=dir>=5 || dir<0?"5":"1";
                string next=Path.Combine(basePath,"Anim"+action+"_"+direction);
                int length=Frames(next);
                if (length==0)
                {
                    next=Path.Combine(basePath,"AnimStatique_"+direction);
                    length=Frames(next);
                }
                if (length==0)
                {
                    next=Path.Combine(basePath,"AnimStatique_1");
                    length=Frames(next);
                }
                if (length==0) throw new FileNotFoundException(next);
                if (clip!=next) {
                    since=Time.time; clip=next;
                    if (Trace) MelonLogger.Msg($"[Osatopia] Flash {Model} {Path.GetFileName(clip)} {length}f dir={dir} state={a}");
                }
                int t=Math.Max(0,(int)((Time.time-since)*25f));
                int index=action=="Course" || action=="Marche"? t%length : Math.Min(t,length-1);
                Frame(Path.Combine(clip,(index+1)+".png"));
                Render.sortingLayerID=Original.sortingLayerID;
                Render.sortingOrder=Original.sortingOrder;
                var mat=Original.sharedMaterial;
                if (mat!=null && mat.renderQueue>0 && Material.renderQueue!=mat.renderQueue)
                    Material.renderQueue=mat.renderQueue;
                Render.enabled=Original.enabled && !OldHidden;
                Original.forceRenderingOff=true;
            }
        }

        internal static void Tick()
        {
            if (string.IsNullOrEmpty(Root) || errors>10) return;
            try
            {
                if (Time.unscaledTime >= nextScan) {
                    nextScan = Time.unscaledTime + 0.18f;
                    Scan();
                }
                foreach (var pair in Active)
                {
                    var x=pair.Value;
                    if (x.Source==null || x.Render==null || x.Original==null || x.Source.dghn?.dgdb==null) continue;
                    try { x.Follow(); }
                    catch (Exception ex) { x.Release();Lost.Add(pair.Key);Error(ex); }
                }
                foreach (int i in Lost) Active.Remove(i);
                Lost.Clear();
            }
            catch(Exception ex) { Error(ex); }
            Cleanup();
        }
        private static void Error(Exception ex)
        {
            if (++errors<4) MelonLogger.Warning("[Osatopia] Flash: "+ex);
        }
        private static void Cleanup()
        {
            if (errors>10)
            {
                foreach (var x in Active.Values) x.Release();
                Active.Clear();
            }
        }
        private static void Scan()
        {
            Seen.Clear();
            // The world and tactical view use separate transform roots. Select
            // active sprites by look in both, ignoring portraits and previews.
            var sprites = Obj.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<EntitySprite>());
            foreach (var obj in sprites)
            {
                if (obj == null || !obj.name.StartsWith("entity_character_-",StringComparison.Ordinal)) continue;
                var sprite = obj.TryCast<EntitySprite>();
                var anim = sprite?.dghn?.dgdb;
                if (anim==null) continue;
                uint model=(uint)(anim.fhtm?.dgcb ?? 0);
                if (!Models.Contains(model) || sprite.GetComponent<MeshRenderer>()==null) continue;
                int key=sprite.gameObject.GetInstanceID();
                Seen.Add(key);
                if (Active.TryGetValue(key,out var old))
                {
                    if (old.Render!=null && old.Model==model) continue;
                    old.Release();
                }
                Active[key]=new Actor(sprite,model);
            }
            foreach (var pair in Active) if (!Seen.Contains(pair.Key)){pair.Value.Release();Lost.Add(pair.Key);}
            foreach(int i in Lost) Active.Remove(i);
            Lost.Clear();
        }
#endif
    }
}
