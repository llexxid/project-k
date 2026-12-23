using System;
using System.IO;
using System.Linq;
using KingdomIdle.Combat;
using KingdomIdle.MageTower;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
using static KingdomIdle.EditorTools.SkillAuthoring;

namespace KingdomIdle.EditorTools
{
    public sealed partial class SkillEditorWindow : EditorWindow
    {
        private const string Root = "Assets/_Project/ScriptableObjects/Skills";
        private static readonly string[] Groups = { "왕국군", "몬스터", "마탑", "공유 상태" };
        private static readonly string[] Folders = { "Player", "Monster", "MageTower", "Status" };
        private static readonly Type[] Types = { typeof(PlayerSkillSO), typeof(MonsterSkillSO), typeof(MageTowerSkillSO), typeof(StatusEffectSO) };

        [SerializeField] private SkillSO _original;
        [NonSerialized] private SkillSO _skill;
        [SerializeField] private StatusEffectSO _statusOriginal;
        [NonSerialized] private StatusEffectSO _status;
        private Object Original => _original != null ? _original : _statusOriginal;
        private Object Draft => _skill != null ? _skill : _status;
        private string _baseline, _saved, _search = "", _file = "", _title = "";
        private int _group;
        private SkillUse _use;
        private Object[] _items;
        private string[] _references;
        private Vector2 _listScroll, _scroll;
        private bool _bloom, _create;

        partial void DrawTest();
        partial void DrawNumbers();
        partial void DrawExport();

        [MenuItem("KingdomIdle/Combat/스킬 제작")]
        public static void Open() => GetWindow<SkillEditorWindow>("스킬 제작").minSize = new Vector2(760, 520);

        private void OnEnable()
        {
            EditorApplication.playModeStateChanged += ModeChanged;
            Load(Original);
        }

        private void OnDisable()
        {
            EditorApplication.playModeStateChanged -= ModeChanged;
            Release();
        }

        private void OnProjectChange() { _items = null; _references = null; _previewJob = null; Repaint(); }
        private void ModeChanged(PlayModeStateChange state)
        {
            if (state is PlayModeStateChange.EnteredEditMode or PlayModeStateChange.EnteredPlayMode) Load(Original);
        }

        private void Release()
        {
            if (Draft != null && !EditorUtility.IsPersistent(Draft)) DestroyImmediate(Draft);
            _skill = null;
            _status = null;
        }

        private void Load(Object asset)
        {
            Release();
            _previewJob = null;
            _original = asset as SkillSO;
            _statusOriginal = asset as StatusEffectSO;
            _bloom = false;
            _references = null;
            _scroll = Vector2.zero;
            if (Original == null) return;
            var copy = Instantiate(Original);
            copy.hideFlags = HideFlags.HideAndDontSave;
            copy.name = Original.name;
            _skill = copy as SkillSO;
            _status = copy as StatusEffectSO;
            _group = Array.IndexOf(Types, Original.GetType());
            _title = _original != null ? _original.nameKor : "";
            _file = Original.name + "_Copy";
            _saved = EditorJsonUtility.ToJson(Original);
            _baseline = EditorJsonUtility.ToJson(copy);
        }

        private bool Dirty => Draft != null && _baseline != EditorJsonUtility.ToJson(Draft);
        private bool Discard() => !Dirty || EditorUtility.DisplayDialog("편집 사본", "저장하지 않은 변경사항을 버릴까요?", "버리기", "취소");

        private void Save()
        {
            if (Original == null || Draft == null || !EditorUtility.IsPersistent(Original)) return;
            if (_saved != EditorJsonUtility.ToJson(Original))
            {
                EditorUtility.DisplayDialog("저장 중단", "다른 곳에서 원본이 바뀌었습니다. 되돌리기로 최신 원본을 확인하세요.", "확인");
                return;
            }
            if (_status != null && EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (_status != null && !EditorUtility.DisplayDialog("공유 상태 저장",
                "이 상태를 참조하는 모든 스킬에 적용됩니다.\n" + string.Join("\n", References()), "저장", "취소")) return;
            Undo.RecordObject(Original, "스킬 변경사항 저장");
            EditorUtility.CopySerializedManagedFieldsOnly(Draft, Original);
            EditorUtility.SetDirty(Original);
            AssetDatabase.SaveAssetIfDirty(Original);
            _saved = EditorJsonUtility.ToJson(Original);
            _baseline = EditorJsonUtility.ToJson(Draft);
            OnProjectChange();
        }

        private void OnGUI()
        {
            using var row = new EditorGUILayout.HorizontalScope();
            using (new EditorGUILayout.VerticalScope(GUILayout.Width(240)))
            {
                _search = EditorGUILayout.TextField(_search, EditorStyles.toolbarSearchField);
                using (var list = new EditorGUILayout.ScrollViewScope(_listScroll))
                {
                    _listScroll = list.scrollPosition;
                    _items ??= Assets<SkillSO>().OrderBy(s => s.SkillId).Cast<Object>()
                        .Concat(Assets<StatusEffectSO>().OrderBy(s => s.name)).ToArray();
                    foreach (var asset in _items)
                    {
                        if (asset == null) continue;
                        string label = asset is SkillSO s ? $"{s.SkillId}  {s.nameKor}" : "상태  " + asset.name;
                        if ((label + " " + asset.name).IndexOf(_search, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (GUILayout.Toggle(asset == Original, new GUIContent(label, AssetDatabase.GetAssetPath(asset)), "Button") &&
                            asset != Original && Discard()) { Load(asset); GUIUtility.ExitGUI(); }
                    }
                }
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode)) DrawCreation();
            }

            using var body = new EditorGUILayout.VerticalScope();
            if (Original == null || Draft == null)
            {
                EditorGUILayout.HelpBox("목록에서 스킬 또는 공유 상태를 선택하세요.", MessageType.Info);
                DrawExport();
                return;
            }
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                GUILayout.Label(Original.name + (Dirty ? " *" : ""), EditorStyles.boldLabel);
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!Dirty || _status != null && EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button("변경사항 저장", EditorStyles.toolbarButton)) { Save(); GUIUtility.ExitGUI(); }
                if (GUILayout.Button("되돌리기", EditorStyles.toolbarButton) && Discard()) { Load(Original); GUIUtility.ExitGUI(); }
                if (GUILayout.Button("위치", EditorStyles.toolbarButton)) EditorGUIUtility.PingObject(Original);
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("임시 사본을 편집 중입니다. 종료하면 저장하지 않은 변경사항이 사라집니다.", MessageType.Info);
            using var view = new EditorGUILayout.ScrollViewScope(_scroll);
            _scroll = view.scrollPosition;
            if (_skill != null)
            {
                DrawSkill();
                DrawNumbers();
                DrawValidation();
                DrawTest();
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || Dirty))
                    DrawAssignment();
                DrawExport();
            }
            else
            {
                _status.status = Choice("상태 종류", _status.status);
                _status.disposition = Choice("성격", _status.disposition);
                _status.policy = Policy(_status.policy);
                EditorGUILayout.SelectableLabel(_status.Guid, GUILayout.Height(18));
                EditorGUILayout.LabelField("영향을 받는 스킬", EditorStyles.boldLabel);
                foreach (var s in _items.OfType<SkillSO>().Where(s => Uses(s, _statusOriginal)))
                    EditorGUILayout.LabelField($"{s.SkillId}  {s.nameKor}");
            }
            DrawReferences();
        }

        private static bool Uses(SkillSO skill, StatusEffectSO status)
        {
            bool Has(SkillAction[] actions) => actions != null &&
                actions.Any(a => a?.effects != null && a.effects.Any(e => e?.status == status));
            return Has(skill.actions) || skill is MageTowerSkillSO m && Has(m.bloomActions);
        }

        private void DrawCreation()
        {
            _create = EditorGUILayout.Foldout(_create, "신규 · 복제", true);
            if (!_create) return;
            _group = GUILayout.SelectionGrid(_group, Groups, 2);
            if (_group < 2) _use = (SkillUse)EditorGUILayout.EnumPopup(_use);
            if (_group < 3)
            {
                EditorGUILayout.LabelField("한글명", EditorStyles.miniLabel);
                _title = EditorGUILayout.TextField(_title);
            }
            EditorGUILayout.LabelField("에셋명", EditorStyles.miniLabel);
            _file = EditorGUILayout.TextField(_file);
            using var guard = new EditorGUI.DisabledScope(!SafeName(_file) || _group < 3 && string.IsNullOrWhiteSpace(_title));
            using var buttons = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("새로 만들기") && Discard()) CreateAsset(false);
            using var copy = new EditorGUI.DisabledScope(Original == null || Original.GetType() != Types[_group] || Dirty);
            if (GUILayout.Button("원본 복제")) CreateAsset(true);
        }

        internal static bool SafeName(string name) => !string.IsNullOrWhiteSpace(name) && name.Trim() == name &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.IndexOfAny(new[] { '/', '\\', '.', ':' }) < 0;

        private void CreateAsset(bool duplicate)
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || !SafeName(_file)) return;
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/_Project/ScriptableObjects", "Skills");
            string folder = Root + "/" + Folders[_group];
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Root, Folders[_group]);
            string path = AssetDatabase.GenerateUniqueAssetPath(folder + "/" + _file + ".asset");
            Object result;
            if (_group == 3)
            {
                var status = duplicate ? Instantiate(_statusOriginal) : CreateInstance<StatusEffectSO>();
                AssetDatabase.CreateAsset(status, path);
                status.SyncGuid();
                result = status;
            }
            else
            {
                var skill = SkillAuthoring.Create(Types[_group], path, _title.Trim(), duplicate ? _original : null);
                if (!duplicate)
                {
                    if (skill is PlayerSkillSO p) p.use = _use;
                    if (skill is MonsterSkillSO m) m.use = _use;
                    skill.baseCooldown = 1;
                }
                result = skill;
            }
            EditorUtility.SetDirty(result);
            AssetDatabase.SaveAssetIfDirty(result);
            _items = null;
            _search = _file = _title = "";
            Load(result);
            GUIUtility.ExitGUI();
        }

        private void DrawValidation()
        {
            string error = SkillValidation.ExecutionError(_skill);
            if (error != null) EditorGUILayout.HelpBox("실행 불가 · " + error, MessageType.Error);
            else if ((error = SkillValidation.RegistrationError(_skill)) != null)
                EditorGUILayout.HelpBox("등록 불가 · " + error, MessageType.Error);
            foreach (string warning in SkillValidation.Warnings(_skill)) EditorGUILayout.HelpBox(warning, MessageType.Warning);
            // 직렬화된 참조 유실은 런타임의 빈 선택 연출과 구별한다.
            using var data = new SerializedObject(_skill);
            var property = data.GetIterator();
            while (property.Next(true))
                if (property.propertyType == SerializedPropertyType.ObjectReference &&
                    property.objectReferenceValue == null && property.objectReferenceInstanceIDValue != 0 &&
                    property.name.EndsWith("prefab", StringComparison.OrdinalIgnoreCase))
                    EditorGUILayout.HelpBox($"유실된 연출 참조 · {property.propertyPath}", MessageType.Warning);
        }
    }
}
