using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D.Sprites;
using UnityEngine;
using Object = UnityEngine.Object;
using Bloom = BloomSpritePreparation;

/// <summary>공용 준비 경로는 등록 원본을 읽기만 한다. 아트 재생성은 별도 메뉴에서 실행한다.</summary>
public static class MageSkillAssetPreparation
{
    const string Art = "Assets/_Project/Art";
    const string Prefabs = "Assets/_Project/Prefabs/VFX/MageTower";
    const string AnimationRoot = Art + "/Animations/VFX/MageTower";
    const string Source = Art + "/VFX/PixelArtRPGVFX/Textures/";
    const string Generated = "AI/comfyui/mage-skills/20260915";
    const string Polished = Art + "/VFX/MageTower/";
    const string Refined = RefinedMageSpritePreparation.Folder;

    readonly struct Layer
    {
        public readonly string Texture;
        public readonly Vector2 Size, Offset;
        public readonly Color Color;
        public readonly int StaticFrame;
        public readonly bool Loop;
        public readonly float Fps;
        public Layer(string texture, float width, float height, Color color, float x = 0, float y = 0, int frame = -1, bool loop = false, float fps = 12)
        { Texture = texture; Size = new Vector2(width, height); Offset = new Vector2(x, y); Color = color; StaticFrame = frame; Loop = loop; Fps = fps; }
    }

    const string RegistryPath = "Assets/MageTower/SO/MageTowerSkillList.asset";

    [MenuItem("KingdomIdle/MageTower/Validate Skill Assets")]
    public static void Build() => ReadRegistry();

    public static MageTowerSkillRegistrySO ReadRegistry()
    {
        var registry = AssetDatabase.LoadAssetAtPath<MageTowerSkillRegistrySO>(RegistryPath);
        if (registry == null || !MageSkillRules.ValidateRoster(registry.skills))
            throw new InvalidOperationException("마탑 등록 목록을 확인하세요. " + RegistryPath);
        return registry;
    }

    public static IEnumerable<GameObject> Visuals(MageTowerSkillSO skill) =>
        skill.actions.Concat(skill.bloomActions)
            .SelectMany(action => new[] { action.prefab, action.castPrefab, action.impactPrefab })
            .Where(prefab => prefab != null).Distinct();

    [MenuItem("KingdomIdle/MageTower/Rebuild Legacy VFX and Icons")]
    static void RebuildArt()
    {
        EnsureFolder(Prefabs); EnsureFolder(AnimationRoot); EnsureFolder(Art + "/Icons/MageTower");
        PrepareDerivedSheets();
        RefinedMageSpritePreparation.Prepare();
        BuildDawnVfx();
        const string cloudTexture = Art + "/VFX/MageTower/LightningCloud.png";
        AssetDatabase.ImportAsset(cloudTexture, ImportAssetOptions.ForceSynchronousImport);
        var cloudImporter = (TextureImporter)AssetImporter.GetAtPath(cloudTexture);
        cloudImporter.textureType = TextureImporterType.Sprite;
        cloudImporter.spriteImportMode = SpriteImportMode.Single;
        cloudImporter.spritePixelsPerUnit = 32;
        cloudImporter.filterMode = FilterMode.Point;
        cloudImporter.mipmapEnabled = false;
        cloudImporter.isReadable = false;
        cloudImporter.npotScale = TextureImporterNPOTScale.None;
        cloudImporter.textureCompression = TextureImporterCompression.Uncompressed;
        cloudImporter.maxTextureSize = 64;
        cloudImporter.SaveAndReimport();
        Color white = new Color(.9f, .9f, .9f), violet = new Color(.85f, .5f, .95f), frost = new Color(.8f, .92f, .94f);
        Color fire = new Color(.9f, .8f, .7f), sage = new Color(.7f, .8f, .65f);
        // Preserve the user's first ThunderEffects art, proportions and 12fps poses.
        Vfx("Lightning",
            new Layer(Refined+"LightningOriginal.png",70f/64f*1.5f,149f/64f*1.5f,Color.white));
        Vfx("IceSpike", new Layer(Source+"Ice/IceSpike.png", 1.8f, 1.8f, frost, y:.6f));
        Vfx("FireTornado", new Layer(Refined+"FireVortexCrown.png", 2.1f, 3.25f, Color.white, loop:true, fps:24));
        Vfx("ArcaneVolley", new Layer(Refined+"StarfallWarm.png", 2.1f, 2.1f, Color.white, loop:true));
        Vfx("StarfallPulse", new Layer(Refined+"StarfallPulse.png", 1.1f, .715f, Color.white, fps:20));
        Vfx("VenomMist",
            new Layer(Art+"/VFX/PoisonEffect/Animation/Sprites/Poison_Effect_05-1.png",3.3f,3f,new Color(1,1,1,.96f),frame:0),
            new Layer(Art+"/VFX/PoisonEffect/Animation/Sprites/Poison_Effect_05-2.png",3f,3f,new Color(1,1,1,.88f),y:.2f,loop:true));
        Vfx("StoneSeal",
            new Layer(Source+"Earth/EarthRock.png",1.8f,1.8f,new Color(.84f,.79f,.7f),x:-.42f,y:.34f),
            new Layer(Source+"Earth/EarthRock.png",2.3f,2.3f,new Color(.91f,.86f,.77f),y:.48f),
            new Layer(Source+"Earth/EarthRock.png",1.6f,1.6f,new Color(.84f,.79f,.7f),x:.44f,y:.28f));
        BuildSanctuary();
        Vfx("SanctuaryHeal",new Layer(Refined+"HealingFeet.png",1.5f,1f,Color.white));
        var meteor = Vfx("Meteor",new Layer(Refined+"MeteorFlight.png",6f,6.5f,Color.white,fps:32));
        EditMeteor(meteor);
        Vfx("MeteorCrater",
            new Layer(Refined+"MeteorGround.png",2.6f,1.18f,Color.white,frame:0),
            new Layer(Refined+"MeteorImpact.png",3.5f,2f,Color.white,fps:18),
            new Layer(Refined+"MeteorEmbers.png",2.6f,1.18f,Color.white,loop:true,fps:16));
        Vfx("VoidRift",new Layer(Refined+"VoidRing.png",4.6f,4.6f,Color.white,loop:true));
        Vfx("VoidCollapse",new Layer(Polished+"VoidCollapseMuted.png",2.4f,2.4f,new Color(1,1,1,.86f)));
        Vfx("GroundTelegraph",new Layer(Refined+"StoneGlyph.png",2.5f,1.5f,Color.white,frame:0));
        Vfx("LightningBloomCloud",
            new Layer(Refined+"StormCloud.png",3.5f,2f,Color.white,frame:0),
            new Layer(Polished+"CloudSparksViolet.png",2f,2f,Color.white,loop:true));
        Vfx("LightningBloomStrike",
            new Layer(Refined+"ThunderBolt.png",4f,4.6f,Color.white,y:1.65f),
            new Layer(Refined+"ThunderImpact.png",4f,4f,Color.white));
        Vfx("IceBloomCrystal",new Layer(Refined+"Glacier.png",3.5f,4f,Color.white,fps:14));
        Vfx("IceBloomWarning",new Layer(Source+"Ice/IceSlam.png",2.8f,1.8f,new Color(.58f,.73f,.83f)));

        // 아트 파일명과 원본 폴더 번호만 사용한다. 스킬 등록과 배정은 제작 창에서 관리한다.
        foreach (var (id, key) in new[] {
            (0, "Lightning"), (1, "IceSpike"), (2, "FireTornado"), (3, "ArcaneVolley"),
            (4, "VenomMist"), (5, "StoneSeal"), (7, "Sanctuary"), (9, "VoidRift") })
        {
            InstallIcon(key, id);
            if (id is not (2 or 9)) InstallBloomIcon(key);
        }
        AssetDatabase.SaveAssets();
    }

    // 새벽의 성역 연출만 갱신한다. 스킬 행동과 등록 목록은 제작 창에서 관리한다.
    public static void RefreshBlooms()
    {
        BuildDawnVfx();
        InstallBloomIcon("Sanctuary");
        AssetDatabase.SaveAssets();
    }

    static void BuildDawnVfx()
    {
        Bloom.Prepare();
        BuildSanctuary(true);
        Vfx("DawnBloomPulse", BloomLayer(Bloom.Heal));
    }

    static Layer BloomLayer(Bloom.Sheet sheet, float y = 0) =>
        new Layer(Refined + sheet.Name + ".png", sheet.Width/32f, sheet.Height/32f, Color.white,
            y:y, loop:sheet.Loop, fps:sheet.Fps);

    static void CopyChanged(string source,string target)
    {
        WriteAtomically(target,File.ReadAllBytes(source));
    }
    public static void WriteAtomically(string target,byte[] bytes)
    {
        if(File.Exists(target) && File.ReadAllBytes(target).SequenceEqual(bytes))return;
        AssetDatabase.ReleaseCachedFileHandles();
        // Windows cannot truncate an imported texture while Unity maps the old file.
        // Replace its directory entry atomically, leaving the meta/GUID untouched.
        string staging="Library/MageIcon-"+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllBytes(staging,bytes);
            if(File.Exists(target))
            {
                try { File.Replace(staging,target,null); }
                catch(IOException) when(File.Exists(staging))
                {
                    // ReplaceFile can fail while merging metadata on a mapped file.
                    // Rename the new entry instead; never truncate the imported asset.
#if UNITY_EDITOR_WIN
                    if(!MoveFileEx(Path.GetFullPath(staging),Path.GetFullPath(target),1u|8u))
                        throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
#else
                    throw;
#endif
                }
            }
            else File.Move(staging,target);
        }
        finally { if(File.Exists(staging))File.Delete(staging); }
    }

#if UNITY_EDITOR_WIN
    [System.Runtime.InteropServices.DllImport("kernel32.dll",EntryPoint="MoveFileExW",CharSet=System.Runtime.InteropServices.CharSet.Unicode,SetLastError=true)]
    [return:System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    static extern bool MoveFileEx(string source,string destination,uint flags);
#endif

    static void InstallIcon(string key,int id)
    {
        string target=Art+"/Icons/MageTower/"+key+".png";
        string source=id switch
        {
            0 => "AI/comfyui/mage-skills/20261001-lightning/Lightning.png",
            3 => "AI/comfyui/mage-vfx/revision6/icons/"+key+".png",
            4 or 5 or 7 => "AI/comfyui/mage-skills/20260918-playability/v2/"+key+".png",
            _ => Generated+"/icons/"+id.ToString("00")+"-"+key+"/icon48.png"
        };
        CopyChanged(source,target);AssetDatabase.ImportAsset(target,ImportAssetOptions.ForceSynchronousImport);
        var importer=(TextureImporter)AssetImporter.GetAtPath(target);
        importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;importer.spritePixelsPerUnit=48;
        importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.isReadable=false;importer.npotScale=TextureImporterNPOTScale.None;importer.textureCompression=TextureImporterCompression.Uncompressed;
        importer.maxTextureSize=64;importer.SaveAndReimport();
    }

    public static void RefreshSanctuary() => BuildSanctuary();

    static GameObject BuildSanctuary(bool dawn = false)
    {
        var ground = new Layer(Refined+"SanctuaryGround.png",5.5f,3.5f,Color.white,loop:true,fps:12/.7f);
        var crest = new Layer(Refined+"SanctuaryCrest.png",2f,2f,Color.white,y:.32f,frame:0);
        var prefab = dawn
            ? Vfx("DawnBloomField", BloomLayer(Bloom.Circle), BloomLayer(Bloom.Wings, .32f), BloomLayer(Bloom.Rays))
            : Vfx("Sanctuary", ground, crest);
        string path=AssetDatabase.GetAssetPath(prefab);
        var root=PrefabUtility.LoadPrefabContents(path);
        try
        {
            var sustain=root.AddComponent<SanctuarySustainVfx>();
            sustain.crest=root.transform.GetChild(1);
            var life=root.GetComponent<PooledSpellVfx>(); life.fadeIn=.32f; life.fadeOut=.32f; life.startScale=1;
            PrefabUtility.SaveAsPrefabAsset(root,path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return prefab;
    }

    static void EditMeteor(GameObject prefab)
    {
        string path=AssetDatabase.GetAssetPath(prefab);
        var root=PrefabUtility.LoadPrefabContents(path);
        try
        {
            root.GetComponent<PooledSpellVfx>().fadeOut=0;
            PrefabUtility.SaveAsPrefabAsset(root,path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    static GameObject Vfx(string key,params Layer[] layers)
    {
        var root=new GameObject(key);var lifetime=root.AddComponent<PooledSpellVfx>();lifetime.lifetime=1;lifetime.fadeOut=.15f;
        bool field = key.EndsWith("BloomField", StringComparison.Ordinal) || key=="VenomMist" || key=="Sanctuary" || key=="VoidRift" || key=="FireTornado";
        if (field || key=="LightningBloomCloud" || key=="GroundTelegraph")
        { lifetime.fadeIn=key=="LightningBloomCloud"?.3f:.12f; lifetime.startScale=.84f; lifetime.fadeOut=.22f; }
        try
        {
            for(int i=0;i<layers.Length;i++)
            {
                var layer=layers[i];
                AssetDatabase.ImportAsset(layer.Texture,ImportAssetOptions.ForceSynchronousImport);
                var importer=(TextureImporter)AssetImporter.GetAtPath(layer.Texture);
                if(importer.filterMode!=FilterMode.Point||importer.mipmapEnabled||importer.isReadable)
                {importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.isReadable=false;importer.SaveAndReimport();}
                var sprites=AssetDatabase.LoadAllAssetsAtPath(layer.Texture).OfType<Sprite>().OrderBy(s=>FrameNumber(s.name)).ToArray();
                if(sprites.Length==0)throw new InvalidOperationException("No sliced sprites: "+layer.Texture);
                var child=new GameObject("Layer"+i);child.transform.SetParent(root.transform,false);child.transform.localPosition=layer.Offset;
                var renderer=child.AddComponent<SpriteRenderer>();renderer.sprite=sprites[Math.Max(0,layer.StaticFrame)];renderer.color=layer.Color;
                CombatVfxOrder.Apply(renderer,key,i);
                renderer.sharedMaterial=AssetDatabase.GetBuiltinExtraResource<Material>("Sprites-Default.mat");
                var size=renderer.sprite.bounds.size;child.transform.localScale=new Vector3(layer.Size.x/size.x,layer.Size.y/size.y,1);
                if(layer.StaticFrame>=0)continue;
                string clipPath=AnimationRoot+"/"+key+"_"+i+".anim";
                var clip=AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if(clip==null){clip=new AnimationClip();AssetDatabase.CreateAsset(clip,clipPath);}clip.frameRate=layer.Fps;
                var settings=AnimationUtility.GetAnimationClipSettings(clip);settings.loopTime=layer.Loop;AnimationUtility.SetAnimationClipSettings(clip,settings);
                bool fieldLoop = layer.Loop && (key is "FireTornado" or "VoidRift" or "Sanctuary" || key.EndsWith("BloomField",StringComparison.Ordinal));
                var keys = new ObjectReferenceKeyframe[fieldLoop ? sprites.Length : sprites.Length+1];
                for(int frame=0;frame<keys.Length;frame++)
                    keys[frame]=new ObjectReferenceKeyframe{time=frame/layer.Fps,value=frame<sprites.Length?sprites[frame]:layer.Loop?sprites[0]:null};
                AnimationUtility.SetObjectReferenceCurve(clip,EditorCurveBinding.PPtrCurve("",typeof(SpriteRenderer),"m_Sprite"),keys);AnimationUtility.SetAnimationEvents(clip,Array.Empty<AnimationEvent>());EditorUtility.SetDirty(clip);
                string controllerPath=AnimationRoot+"/"+key+"_"+i+".controller";
                var controller=AssetDatabase.LoadAssetAtPath<AnimatorController>(controllerPath);
                if(controller==null)controller=AnimatorController.CreateAnimatorControllerAtPath(controllerPath);
                var machine=controller.layers[0].stateMachine;var state=machine.defaultState??machine.AddState("Play");state.motion=clip;machine.defaultState=state;EditorUtility.SetDirty(controller);
                child.AddComponent<Animator>().runtimeAnimatorController=controller;
            }
            return PrefabUtility.SaveAsPrefabAsset(root,Prefabs+"/"+key+".prefab");
        }
        finally { Object.DestroyImmediate(root); }
    }
    static int FrameNumber(string name)
    {
        var match=System.Text.RegularExpressions.Regex.Match(name,@"(\d+)$");
        return match.Success && int.TryParse(match.Value,out int value)?value:0;
    }
    static void InstallBloomIcon(string key)
    {
        string target=Art+"/Icons/MageTower/"+key+"_Bloom.png";
        if (!Bloom.WriteIcon(key,target))
        {
            string source="AI/comfyui/mage-vfx/revision6/icons/"+key+"_Bloom.png";
            if(!File.Exists(source))throw new FileNotFoundException("Bloom icon missing",source);
            CopyChanged(source,target);
        }
        AssetDatabase.ImportAsset(target,ImportAssetOptions.ForceSynchronousImport);
        var importer=(TextureImporter)AssetImporter.GetAtPath(target);
        importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=SpriteImportMode.Single;importer.spritePixelsPerUnit=48;
        importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.isReadable=false;importer.npotScale=TextureImporterNPOTScale.None;
        importer.textureCompression=TextureImporterCompression.Uncompressed;importer.maxTextureSize=64;importer.SaveAndReimport();
    }
    static void PrepareDerivedSheets()
    {
        var factories=new SpriteDataProviderFactories();factories.Init();
        foreach(string path in Directory.GetFiles(Polished,"*.png"))
        {
            string normalized=path.Replace('\\','/');if(normalized.EndsWith("LightningCloud.png"))continue;
            AssetDatabase.ImportAsset(normalized,ImportAssetOptions.ForceSynchronousImport);
            var importer=(TextureImporter)AssetImporter.GetAtPath(normalized);
            bool single=normalized.EndsWith("MeteorScorch.png") || normalized.EndsWith("MeteorBody64.png");
            importer.textureType=TextureImporterType.Sprite;importer.spriteImportMode=single?SpriteImportMode.Single:SpriteImportMode.Multiple;
            importer.spritePixelsPerUnit=32;importer.filterMode=FilterMode.Point;importer.mipmapEnabled=false;importer.isReadable=false;
            importer.npotScale=TextureImporterNPOTScale.None;importer.textureCompression=TextureImporterCompression.Uncompressed;importer.alphaIsTransparency=true;
            if(!single)
            {
                var provider=factories.GetSpriteEditorDataProviderFromObject(importer);provider.InitSpriteEditorDataProvider();
                var previous=provider.GetSpriteRects();var rects=new SpriteRect[6];string key=Path.GetFileNameWithoutExtension(path);
                for(int i=0;i<6;i++)rects[i]=new SpriteRect{name=key+"_"+i,rect=new Rect(0,(5-i)*64,64,64),alignment=SpriteAlignment.Center,pivot=new Vector2(.5f,.5f),spriteID=i<previous.Length?previous[i].spriteID:GUID.Generate()};
                provider.SetSpriteRects(rects);
                var names=provider.GetDataProvider<ISpriteNameFileIdDataProvider>();names.SetNameFileIdPairs(rects.Select(r=>new SpriteNameFileIdPair(r.name,r.spriteID)));
                provider.Apply();
            }
            importer.SaveAndReimport();
        }
    }
    static void EnsureFolder(string folder)
    {
        if(AssetDatabase.IsValidFolder(folder))return;string parent=Path.GetDirectoryName(folder).Replace('\\','/');EnsureFolder(parent);AssetDatabase.CreateFolder(parent,Path.GetFileName(folder));
    }
}
