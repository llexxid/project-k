using System;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

namespace KingdomIdle.UGUI.Editor
{
    public static class GameplayLoadingPreparation
    {
        public const string PrefabPath = "Assets/UGUI/Prefabs/Overlays/Overlay_GameplayLoading.prefab";
        private const string ArtPath = "Assets/UGUI/Art/Loading";

        public const string ErrorPath = "Assets/UGUI/Prefabs/Popups/Popup_LoadingError.prefab";

        [MenuItem("KingdomIdle/UGUI/Rebuild Loading Overlays")]
        public static void RebuildOverlays()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode first.");
            var catalog = AssetDatabase.LoadAssetAtPath<UIViewCatalog>(PrefabGenUtil.CatalogPath);
            if (catalog == null) throw new InvalidOperationException("UI catalog is missing.");
            F.Font = UguiGenAssets.Font;
            if (F.Font == null) throw new InvalidOperationException("Loading font is missing.");
            var error = GenerateError();
            var gameplay = GenerateGameplay();
            var full = OverlayGens.GenerateLoading();
            if (!error || !gameplay || !full) throw new InvalidOperationException("Loading prefab save failed.");
            catalog.overlayGameplayLoading = gameplay;
            catalog.overlayLoading = full;
            catalog.popupLoadingError = error;
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssetIfDirty(catalog);
        }

        internal static LoadingIndicator CreateIndicator(RectTransform root)
        {
            var image = F.Box(root, "Indicator", Color.white, rounded: false, raycast: false);
            var indicator = image.gameObject.AddComponent<LoadingIndicator>();
            indicator.image = image;
            indicator.frames = new Sprite[8];
            for (int i = 0; i < indicator.frames.Length; i++)
                indicator.frames[i] = AssetDatabase.LoadAssetAtPath<Sprite>($"{ArtPath}/loading_{i:00}.png")
                    ?? throw new InvalidOperationException($"Missing loading frame {i}");
            image.sprite = indicator.frames[0];
            image.type = UnityEngine.UI.Image.Type.Simple;
            F.AnchorCenter(image.rectTransform, 256f, 256f);
            return indicator;
        }

        internal static GameObject GenerateGameplay()
        {
            var root = F.Root("Overlay_GameplayLoading");
            F.Stretch(root);
            var view = root.gameObject.AddComponent<GameplayLoadingOverlayView>();
            view.dim = F.Box(root, "Dim", new Color(0f, 0f, 0f, .3f), rounded: false, raycast: true);
            F.Stretch(view.dim.rectTransform);
            view.indicator = CreateIndicator(root);
            return PrefabGenUtil.SavePrefab(root.gameObject, PrefabPath);
        }

        internal static GameObject GenerateError()
        {
            var template = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabGenUtil.PrefabRoot + "/Popups/Popup_EquipmentAction.prefab");
            var root = UnityEngine.Object.Instantiate(template);
            root.name = "Popup_LoadingError";
            var dialog = root.GetComponent<EquipmentActionDialog>();
            var view = root.AddComponent<LoadingErrorPopupView>();
            dialog.panel.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 620);
            dialog.title.text = "로딩 오류";
            view.message = dialog.description;
            view.message.richText = false;
            view.message.enableAutoSizing = true;
            view.message.fontSizeMax = view.message.fontSize;
            view.message.fontSizeMin = 26;
            view.confirm = dialog.confirm;
            view.label = view.confirm.GetComponentInChildren<TMPro.TMP_Text>();
            view.label.text = "다시 시도";
            UnityEngine.Object.DestroyImmediate(dialog.cancel.gameObject);
            UnityEngine.Object.DestroyImmediate(dialog.backdrop);
            UnityEngine.Object.DestroyImmediate(dialog.recommendation.transform.parent.gameObject);
            foreach (var toggle in dialog.panel.GetComponentsInChildren<UnityEngine.UI.Toggle>(true))
                UnityEngine.Object.DestroyImmediate(toggle.gameObject);
            UnityEngine.Object.DestroyImmediate(dialog);
            return PrefabGenUtil.SavePrefab(root, ErrorPath);
        }

        public static void Prepare()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Exit Play Mode before preparing loading assets.");
            for (int i = 0; i < 8; i++)
            {
                string path = $"{ArtPath}/loading_{i:00}.png";
                var importer = AssetImporter.GetAtPath(path) as TextureImporter;
                if (importer == null) throw new InvalidOperationException("Loading frame is missing: " + path);
                importer.textureType = TextureImporterType.Sprite;
                importer.spriteImportMode = SpriteImportMode.Single;
                importer.alphaIsTransparency = true;
                importer.mipmapEnabled = false;
                importer.isReadable = false;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.textureCompression = TextureImporterCompression.Uncompressed;
                importer.SaveAndReimport();
            }
            RebuildOverlays();

            const string atlasPath = "Assets/_Project/Art/Atlases/Atlas_UI.spriteatlasv2";
            AssetDatabase.ImportAsset(atlasPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            var atlas = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
            if (atlas == null) throw new InvalidOperationException("Atlas_UI is missing.");
            var art = AssetDatabase.LoadAssetAtPath<DefaultAsset>(ArtPath);
            bool exists = Array.Exists(SpriteAtlasExtensions.GetPackables(atlas), item => item == art);
            if (!exists)
            {
                var asset = SpriteAtlasAsset.Load(atlasPath);
                asset.Add(new UnityEngine.Object[] { art });
                SpriteAtlasAsset.Save(asset, atlasPath);
                AssetDatabase.ImportAsset(atlasPath, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
