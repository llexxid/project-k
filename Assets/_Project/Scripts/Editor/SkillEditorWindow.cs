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
        private Vector2 _listScroll, _scroll, _descriptionScroll;
        private bool _bloom, _create;
        private GUIStyle _sectionStyle;
        private GUIStyle SectionStyle => _sectionStyle ??= new GUIStyle(EditorStyles.helpBox)
        {
            padding = new RectOffset(12, 12, 10, 10), margin = new RectOffset(4, 4, 5, 5)
        };

        partial void DrawTest();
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
            _scroll = _descriptionScroll = Vector2.zero;
            ResetDescription();
            _expanded.Clear();
            _visuals.Clear();
            if (Original == null) return;
            var copy = Instantiate(Original);
            copy.hideFlags = HideFlags.HideAndDontSave;
            copy.name = Original.name;
            _skill = copy as SkillSO;
            _status = copy as StatusEffectSO;
            if (_skill != null && _skill.actions.Length == 1) _expanded.Add(_skill.actions[0]);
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
                EditorGUILayout.LabelField("스킬 · 공유 상태 찾기", EditorStyles.boldLabel);
                _search = EditorGUILayout.TextField(_search, EditorStyles.toolbarSearchField);
                using (var list = new EditorGUILayout.ScrollViewScope(_listScroll))
                {
                    _listScroll = list.scrollPosition;
                    _items ??= Assets<SkillSO>().OrderBy(s => s.SkillId).Cast<Object>()
                        .Concat(Assets<StatusEffectSO>().OrderBy(s => s.name)).ToArray();
                    foreach (var asset in _items)
                    {
                        if (asset == null) continue;
                        string label = asset is SkillSO s ? $"{s.SkillId}  {s.nameKor}" : "상태  " + StatusName((StatusEffectSO)asset);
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
                string name = _skill != null ? $"{Groups[Array.IndexOf(Types, _skill.GetType())]}  /  {_skill.nameKor}" : StatusName(_status);
                GUILayout.Label(new GUIContent(name + (Dirty ? " *" : ""), Original.name), EditorStyles.boldLabel, GUILayout.MinWidth(40));
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!Dirty || _status != null && EditorApplication.isPlayingOrWillChangePlaymode))
                    if (GUILayout.Button("변경사항 저장", EditorStyles.toolbarButton)) { Save(); GUIUtility.ExitGUI(); }
                if (GUILayout.Button("되돌리기", EditorStyles.toolbarButton) && Discard()) { Load(Original); GUIUtility.ExitGUI(); }
                if (GUILayout.Button("원본 찾기", EditorStyles.toolbarButton)) EditorGUIUtility.PingObject(Original);
            }
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                EditorGUILayout.HelpBox("임시 사본을 편집 중입니다. 종료하면 저장하지 않은 변경사항이 사라집니다.", MessageType.Info);
            if (_skill is MageTowerSkillSO)
            {
                bool bloom = GUILayout.Toolbar(_bloom ? 1 : 0, new[] { "일반형", "개화형" }) == 1;
                if (bloom != _bloom)
                {
                    _bloom = bloom;
                    _scroll = _descriptionScroll = Vector2.zero;
                    GUI.FocusControl(null);
                    ResetDescription();
                    GUIUtility.ExitGUI();
                }
            }

            float previousWidth = EditorGUIUtility.labelWidth;
            try
            {
                EditorGUIUtility.labelWidth = 155;
                using var panes = new EditorGUILayout.HorizontalScope();
                bool split = _skill != null && position.width >= 1080;
                using (var view = new EditorGUILayout.ScrollViewScope(_scroll))
                {
                    _scroll = view.scrollPosition;
                    DrawBody(split);
                }
                if (!split) return;
                using var side = new EditorGUILayout.ScrollViewScope(_descriptionScroll,
                    GUILayout.Width(DescriptionWidth));
                _descriptionScroll = side.scrollPosition;
                EditorGUIUtility.labelWidth = 115;
                DrawDescription();
            }
            finally { EditorGUIUtility.labelWidth = previousWidth; }
        }

        private void DrawBody(bool split)
        {
            if (_skill != null)
            {
                DrawSkill(split);
                DrawValidation();
                DrawTest();
                using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode || Dirty))
                    DrawAssignment();
                DrawExport();
            }
            else
            {
                EditorGUILayout.LabelField("공유 상태 설정", EditorStyles.boldLabel);
                _status.status = Choice("상태 종류", _status.status);
                _status.disposition = Choice("대상에게 미치는 영향", _status.disposition);
                _status.policy = Policy(_status.policy);
                EditorGUILayout.LabelField("원본 파일", _status.name);
                EditorGUILayout.LabelField("상태 식별자 (자동 지정)", EditorStyles.miniLabel);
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
            _create = EditorGUILayout.Foldout(_create, "새로 만들기 · 원본 복제", true);
            if (!_create) return;
            _group = GUILayout.SelectionGrid(_group, Groups, 2);
            if (_group < 2) _use = Choice("", _use);
            if (_group < 3)
            {
                EditorGUILayout.LabelField("게임에 표시할 이름", EditorStyles.miniLabel);
                _title = EditorGUILayout.TextField(_title);
            }
            EditorGUILayout.LabelField("저장할 파일 이름 (확장자 제외)", EditorStyles.miniLabel);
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

        private static string FriendlyMessage(string message) => message?
            .Replace("Ignore", Term(StackPolicy.Ignore)).Replace("MageProjectile", "왕국군 투사체(MageProjectile) 컴포넌트")
            .Replace("행동 키", "행동 식별 번호").Replace("효과 키", "효과 식별 번호")
            .Replace("재조준", "대상 다시 선택").Replace("쿨다운", "재사용 대기시간")
            .Replace("HUD", "전투 화면").Replace("한글 이름", "표시 이름")
            .Replace("개화 행동 배열이 없습니다.", "개화형 행동 목록을 확인하세요.")
            .Replace("상태 행동이 없습니다.", "‘상태 상세 효과 추가’를 눌러 변화를 지정하세요.")
            .Replace("행동이 없습니다.", "‘행동 추가’로 첫 행동을 만드세요.")
            .Replace("효과가 없습니다.", "‘효과 추가’를 눌러 이 행동에 효과를 넣으세요.");

        private void DrawValidation()
        {
            string error = SkillValidation.ExecutionError(_skill);
            if (error != null) EditorGUILayout.HelpBox("테스트 불가 · " + FriendlyMessage(error), MessageType.Error);
            else if ((error = SkillValidation.RegistrationError(_skill)) != null)
                EditorGUILayout.HelpBox("등록 불가 · " + FriendlyMessage(error), MessageType.Error);
            foreach (string warning in SkillValidation.Warnings(_skill)) EditorGUILayout.HelpBox(FriendlyMessage(warning), MessageType.Warning);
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
