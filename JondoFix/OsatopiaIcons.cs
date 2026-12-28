using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using HarmonyLib;
using Il2CppInterop.Runtime;
using Il2CppAnkama.AddressableUtilities.Runtime;
using MelonLoader;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceLocations;
using UnityEngine.ResourceManagement.ResourceProviders;

namespace JondoFix
{
    // Private icons supplied with the event. Never overwrite Unity's catalog files.
    internal static class OsatopiaIcons
    {
        private const string Prefix = "osatopia-icon:";
        private static readonly string Root = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_ICONS");
        private static readonly bool Trace = Environment.GetEnvironmentVariable("JONDO_OSATOPIA_TRACE") == "1";
        private static Dictionary<string,string> hashes;
        private static readonly Dictionary<string,Sprite> cache = new();
        private static readonly Dictionary<int,int> items = new();
        private static readonly Dictionary<int,int> spells = new();
        private static readonly Dictionary<int,int> alterations = new();
        internal static int Alteration(int id, int original) =>
            alterations.TryGetValue(id, out var icon) ? icon : original;
        private static ResourceLocationMap locator;
        internal static ushort Portrait(int id) => (ushort)(locator!=null ? id : 0);
        internal static int Item(int id,int original) => items.TryGetValue(id,out var icon) ? icon : original;
        internal static int Spell(int id,int original) => spells.TryGetValue(id,out var icon) ? icon : original;
        private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
        internal static void Install(JsonElement data, bool seven)
        {
            if (string.IsNullOrEmpty(Root) || locator != null) return;
            try
            {
                var bytes=File.ReadAllBytes(Path.Combine(Root,"icons.json"));
                var expected=seven ? "CB93D88BAFDCF49F0668578296B074CB7F531E7FF73A6971935182EB8FA6CA91"
                    : "D1CD2CE2791176F003AAA22AF925E70CF9B15BB2C249A375BBC5891F939824E4";
                if (!seven && data.TryGetProperty("treats",out _))
                    expected="A6AC5DC76B2F931A7B41FA40EEFEBC248A8385FE6358FE511BB42AC0C906BE21";
                if (seven && data.GetProperty("items").EnumerateArray().Any(item => item.GetProperty("id").GetInt32() == 20763))
                    expected="D82D73E7A061888F0B5308F02EE51BFB8300890A3387A40E70DEC581B8AC3FA1";
                if (seven && data.TryGetProperty("regions",out _))
                    expected="595123C8C6774B5CB6C2C4AD704F6F3140420EB538AF42CDAF16089021D42216";
                if (!seven && data.TryGetProperty("regions",out _))
                    expected="139AFCE3DF185F9E9796759E643CCBAD3A8C1684C9A685CBFD49A46A184F58BC";
                if (!seven && data.TryGetProperty("bestiology",out _))
                    expected="60591C05D64CB1CB72A9E5B9544FC784585C3946FB2386178501F807EED95B97";
                if (!seven && data.TryGetProperty("milestones",out _))
                    expected="949CB61944E1602D12FB516518483679733E801BE58F8CD5214154D55F4D3770";
                if (data.TryGetProperty("trainers",out _))
                    expected=seven ? "18CAF2D08C85E8E3C9F4BA1B49D5BCAF80A35A7057A32E606449641B8F3F6718"
                                   : "CF5D046678784BA741A1DDDEBC6250552B42D8DE53CA06EB821489174FD076E3";
                if (Hash(bytes)!=expected) throw new InvalidDataException("Incorrect season or icon list");
                hashes=JsonSerializer.Deserialize<Dictionary<string,string>>(bytes);
                var album=Path.Combine(Root,"album.json");
                if (File.Exists(album))
                {
                    var index=File.ReadAllBytes(album);
                    var expectedAlbum=seven
                        ? "0EDE8FBA35D0C374C3F372B4B4967F6E667CB1733AF3EE9089A0D9600B824995"
                        : "5693E72EB3E0DBBCE6D5253398B937ADC813FAB5DFD28C205DB98E10EDBA79BB";
                    if (Hash(index)==expectedAlbum)
                        foreach (var pair in JsonSerializer.Deserialize<Dictionary<string,string>>(index))
                            hashes.Add(pair.Key,pair.Value);
                }
                var locations = new ResourceLocationMap("OsatopiaIcons",hashes.Count);
                var aliases = new Dictionary<string,string>();
                var bySpell = new Dictionary<int,string>();
                var types = new Dictionary<string,AddressableEntryType>();
                foreach (var prop in typeof(AddressableIcons).GetProperties(BindingFlags.Static | BindingFlags.Public))
                {
                    if (prop.PropertyType!=typeof(AddressableEntryType)) continue;
                    var t=prop.GetValue(null) as AddressableEntryType;
                    string path=t?.pathPrefix;
                    if (path==null) continue;
                    if (Trace && (path.Contains("monster") || path.Contains("spell") || path.Contains("item")))
                        MelonLogger.Msg("[Osatopia] Icon path " + path + "..." + t.extension);
                    if (path=="items/{0}") types["items"]=t;
                    if (path=="monsters/{0}") types["monsters"]=t;
                    if (path=="spells/sort_{0}") types["spells"]=t;
                }
                string Address(string kind,int n) => types.TryGetValue(kind,out var t)
                    ? new AddressableEntry(t,n).address : (kind=="spells"?"spells/sort_":kind+"/")+n+".png";
                foreach (var row in data.GetProperty("spells").EnumerateArray())
                {
                    int id=row.GetProperty("id").GetInt32(), n=row.GetProperty("iconId").GetInt32();
                    string key="spells/"+n;
                    // VII's Caraboom has no picture 10629 in 2.69.3.9. Only
                    // its own caster's glyph is available for that one spell.
                    if (seven && id==22401 && n==10629 && !hashes.ContainsKey(key))
                        key="spells/10435";
                    if (!hashes.ContainsKey(key)) continue;
                    // Isolated range for event spells. Never replace a live spell's image.
                    int number=30000+spells.Count;
                    aliases[Address("spells",number)]=key;
                    spells.Add(id,number);
                    bySpell[id]=key;
                }
                foreach (var mob in data.GetProperty("monsters").EnumerateArray())
                {
                    int id=mob.GetProperty("id").GetInt32();
                    if (hashes.ContainsKey("monsters/"+id))
                        aliases[Address("monsters",id)]="monsters/"+id;
                }
                foreach (var row in data.GetProperty("items").EnumerateArray())
                {
                    int id=row.GetProperty("id").GetInt32(), n=row.GetProperty("iconId").GetInt32();
                    if (!hashes.ContainsKey("items/"+n)) continue;
                    items[id]=9000000+id;
                    aliases[Address("items",items[id])]="items/"+n;
                }
                // AlterationData also references item bitmaps. Keep these separate
                // from the real item and spell IDs and from other client effects.
                if (!seven && data.TryGetProperty("alterations", out var effects))
                    foreach (var row in effects.EnumerateArray())
                    {
                        int id = row.GetProperty("id").GetInt32(), n = row.GetProperty("iconId").GetInt32();
                        if (!hashes.ContainsKey("items/" + n)) continue;
                        int localId = 9100000 + id;
                        aliases[Address("items", localId)] = "items/" + n;
                        alterations[id] = localId;
                    }
                // The old combat-item renderer supplied a dynamic icon. Keep zero
                // untouched for every other item and use the exact summon it grants.
                foreach (var form in data.GetProperty("deck").EnumerateArray())
                {
                    int id=form.GetProperty("item").GetInt32();
                    int monster=form.GetProperty("monster").GetInt32();
                    if (!bySpell.TryGetValue(form.GetProperty("spell").GetInt32(),out var key)) continue;
                    // The 2022 tokens share generic bitmap 223072. The summon
                    // carries the distinct portrait for each species.
                    if (seven || !items.ContainsKey(id))
                    {
                        items[id]=9000000+id;
                        aliases[Address("items",items[id])]=key;
                    }
                    if (seven)
                    {
                        aliases[Address("monsters",monster)]=key;
                        // Brutal variants keep the species' summon spell and portrait.
                        int variant=monster switch { 6988=>7148, 6984=>7149, 6982=>7150, 6986=>7151, _=>0 };
                        if (variant!=0 && !hashes.ContainsKey("monsters/"+variant))
                            aliases[Address("monsters",variant)]=key;
                    }
                }
                var type=Il2CppType.Of<Sprite>();
                var provider=Il2CppType.Of<BundledAssetProvider>().FullName;
                foreach (var (address, key) in aliases)
                {
                    foreach (var size in new[]{"1x","2x"})
                    {
                        var r=new ResourceLocationBase(address,Prefix+size+"/"+key+".png",provider,type,Array.Empty<IResourceLocation>());
                        var location=r.Cast<IResourceLocation>();
                        locations.Add(address,location);
                        locations.Add(size,location);
                    }
                }
                var h=new HarmonyLib.Harmony("com.jondo.osatopia.pictures");
                h.Patch(typeof(BundledAssetProvider).GetMethod("Provide"), prefix:new HarmonyMethod(
                    typeof(OsatopiaIcons).GetMethod(nameof(Provide),BindingFlags.NonPublic|BindingFlags.Static)));
                Addressables.AddResourceLocator(locations.Cast<IResourceLocator>(),null,null);
                locator=locations;
                MelonLogger.Msg($"[Osatopia] Icons registered {aliases.Count}.");
            }
            catch(Exception e)
            {
                items.Clear();
                alterations.Clear();
                spells.Clear();
                MelonLogger.Warning("[Osatopia] Icon setup: "+e);
            }
        }

        internal static Sprite Album(string name)
        {
            string key="album/"+name;
            if (hashes==null || !hashes.ContainsKey(key)) return null;
            try { return Read(key); }
            catch (IOException) { return null; }
            catch (InvalidDataException) { return null; }
        }

        internal static Sprite Preview(int icon)
        {
            string key="spells/"+icon;
            return hashes!=null && hashes.ContainsKey(key) ? Read(key) : null;
        }

        private static Sprite Read(string key)
        {
            if (cache.TryGetValue(key,out var loaded) && loaded!=null) return loaded;
            if (!hashes.TryGetValue(key,out var expected)) throw new InvalidDataException("Unknown icon");
            var file=new FileInfo(Path.Combine(Root,key+".png"));
            if (file.Length>1048576) throw new InvalidDataException(key);
            var bytes=File.ReadAllBytes(file.FullName);
            if (!Hash(bytes).Equals(expected,StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(key);
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,false);
            tex.wrapMode=TextureWrapMode.Clamp;
            tex.filterMode=FilterMode.Bilinear;
            if (!ImageConversion.LoadImage(tex,bytes,true))
            {
                UnityEngine.Object.Destroy(tex);
                throw new InvalidDataException(key);
            }
            var pic=Sprite.Create(tex,new Rect(0,0,tex.width,tex.height),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
            pic.name=Prefix+key;
            cache[key]=pic;
            return pic;
        }
        private static bool Provide(ProvideHandle __0)
        {
            var id=__0.Location.InternalId;
            if (id==null || !id.StartsWith(Prefix,StringComparison.Ordinal)) return true;
            try
            {
                if (Trace) MelonLogger.Msg("[Osatopia] Icon load "+id+" "+__0.Type.FullName);
                var pic=Read(id.Substring(Prefix.Length+3,id.Length-Prefix.Length-7));
                __0.Complete<Sprite>(pic,true,null);
            }
            catch (Exception ex)
            {
                MelonLogger.Warning("[Osatopia] Icon load failed: "+ex);
                if (__0.IsValid) __0.Complete<Sprite>(null,false,new Il2CppSystem.Exception("Unavailable icon"));
            }
            return false;
        }
    }
}
