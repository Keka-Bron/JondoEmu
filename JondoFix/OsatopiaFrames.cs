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
        private static readonly string Root = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_FRAMES");
        private static readonly HashSet<uint> Models = new() {
            6912,6915,6916,6932,6933,6934,6935,7598,7604,7605,7606,7607,7610,7654,7655,7656,7657,7660,7661,7662,7663,7668
        };
        private static readonly Dictionary<int, Actor> Active = new();
        private static readonly HashSet<int> Seen = new();
        private static readonly List<int> Lost = new();
        private static readonly Dictionary<string,Clip> Clips = new();
        // Decoded pictures, shared by every actor. Reading and decoding a PNG at each change
        // of picture cost milliseconds per actor, 25 times a second. A picture is 1 MB of
        // video memory, hence the limit; the ones unused for longest go first.
        private const int MostPictures = 256;
        private static readonly Dictionary<string,Picture> Pictures = new();
        private static int errors;
        private static float nextScan;
        private static readonly bool Trace = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_TRACE") == "1";

        private sealed class Clip
        {
            internal string Folder;
            internal string[] Files;
        }

        private sealed class Picture
        {
            internal Texture2D Texture;
            internal Sprite Sprite;
            internal int Used;
            internal void Release()
            {
                if (Sprite!=null) Obj.Destroy(Sprite);
                if (Texture!=null) Obj.Destroy(Texture);
            }
        }

        private static Clip ClipOf(string folder)
        {
            if (Clips.TryGetValue(folder, out var clip)) return clip;
            var files = new List<string>();
            while (files.Count < 250)
            {
                string file = Path.Combine(folder,(files.Count+1)+".png");
                if (!File.Exists(file)) break;
                files.Add(file);
            }
            return Clips[folder] = new Clip { Folder=folder, Files=files.ToArray() };
        }

        // Asked for on every tick, also for the picture already shown: what is on screen is
        // never the one unused for longest.
        private static Sprite PictureOf(string path)
        {
            int now = Time.frameCount;
            if (Pictures.TryGetValue(path, out var known))
            {
                if (known.Sprite!=null && known.Texture!=null) { known.Used=now; return known.Sprite; }
                known.Release();
                Pictures.Remove(path);
            }
            if (Pictures.Count >= MostPictures) DropOldest(now);
            var made = new Picture { Used=now, Texture=new Texture2D(2,2,TextureFormat.RGBA32,false) };
            // The client unloads what no scene refers to whenever it changes map.
            made.Texture.hideFlags = HideFlags.HideAndDontSave;
            made.Texture.wrapMode = TextureWrapMode.Clamp;
            made.Texture.filterMode = FilterMode.Bilinear;
            if (!ImageConversion.LoadImage(made.Texture,File.ReadAllBytes(path),true) ||
                made.Texture.width!=512 || made.Texture.height!=512)
            {
                made.Release();
                throw new InvalidDataException(path);
            }
            made.Sprite = Sprite.Create(made.Texture,new Rect(0,0,512,512),new Vector2(0.5f,72f/256f),
                2f,0,SpriteMeshType.FullRect);
            made.Sprite.hideFlags = HideFlags.HideAndDontSave;
            Pictures[path] = made;
            return made.Sprite;
        }

        private static void DropOldest(int now)
        {
            string oldest = null;
            int used = now-1; // whatever was drawn on the previous tick may still be on screen
            foreach (var pair in Pictures)
                if (pair.Value.Used < used) { used=pair.Value.Used; oldest=pair.Key; }
            if (oldest==null) return;
            Pictures[oldest].Release();
            Pictures.Remove(oldest);
        }

        private sealed class Actor
        {
            internal EntitySprite Source;
            internal MeshRenderer Original;
            internal SpriteRenderer Render;
            internal Material Material;
            internal uint Model;
            internal bool OldHidden;
            private Clip clip;
            private string shown;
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
            }
            internal void Release()
            {
                if (Original!=null) Original.forceRenderingOff=OldHidden;
                if (Render!=null) Obj.Destroy(Render.gameObject);
                if (Material!=null) Obj.Destroy(Material);
            }
            private void Frame(string path)
            {
                var sprite=PictureOf(path);
                if (path==shown && Render.sprite!=null) return;
                Render.sprite=sprite;
                shown=path;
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
                else if (a.Contains("Attaque") || a.Contains("Cast") || a.Contains("Sort")) {
                    int start=a.IndexOf("Attaque",StringComparison.Ordinal);
                    int end=start+7;
                    if (start>=0) while (end<a.Length && a[end]>='0' && a[end]<='9') end++;
                    action=start>=0 && end>start+7 ? a.Substring(start,end-start) : "Attaque0";
                }
                else if (a.Contains("Course")) action="Course";
                else if (a.Contains("Marche")) action="Marche";
                var position=Source.transform.position;
                if ((last-position).sqrMagnitude>0.001f) moving=3;
                else if (moving>0) moving--;
                last=position;
                if (moving>0 && action=="Statique") action="Marche";
                string direction=dir>=5 || dir<0?"5":"1";
                var next=ClipOf(Path.Combine(basePath,"Anim"+action+"_"+direction));
                if (next.Files.Length==0 && action.StartsWith("Attaque",StringComparison.Ordinal))
                    next=ClipOf(Path.Combine(basePath,"AnimAttaque0_"+direction));
                if (next.Files.Length==0) next=ClipOf(Path.Combine(basePath,"AnimStatique_"+direction));
                if (next.Files.Length==0) next=ClipOf(Path.Combine(basePath,"AnimStatique_1"));
                int length=next.Files.Length;
                if (length==0) throw new FileNotFoundException(next.Folder);
                if (clip!=next) {
                    since=Time.time; clip=next;
                    if (Trace) MelonLogger.Msg($"[Osatopia] Flash {Model} {Path.GetFileName(clip.Folder)} {length}f dir={dir} state={a}");
                }
                int t=Math.Max(0,(int)((Time.time-since)*25f));
                int index=action=="Course" || action=="Marche"? t%length : Math.Min(t,length-1);
                Frame(clip.Files[index]);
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
                foreach (var x in Pictures.Values) x.Release();
                Pictures.Clear();
            }
        }
        private static void Scan()
        {
            Seen.Clear();
            // The world and tactical view use separate transform roots. Select
            // active sprites by look in both, ignoring portraits and previews.
            // Unsorted: FindObjectsOfType orders all of them by id at each scan.
            var sprites = Obj.FindObjectsByType(Il2CppInterop.Runtime.Il2CppType.Of<EntitySprite>(),
                FindObjectsSortMode.None);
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
                // A local installation may have just one of the two season packs.
                if (ClipOf(Path.Combine(Root,model.ToString(),"AnimStatique_1")).Files.Length==0) continue;
                Active[key]=new Actor(sprite,model);
            }
            foreach (var pair in Active) if (!Seen.Contains(pair.Key)){pair.Value.Release();Lost.Add(pair.Key);}
            foreach(int i in Lost) Active.Remove(i);
            Lost.Clear();
        }
    }
}
