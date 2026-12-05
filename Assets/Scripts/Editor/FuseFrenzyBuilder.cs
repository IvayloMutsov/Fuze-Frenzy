#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace FuseFrenzy.EditorTools
{
    /// <summary>
    /// One-click builder: FuseFrenzy > Build Scenes And Prefabs.
    /// Creates animation clips + controllers, the Player / Pickup / Explosion prefabs, GameScene
    /// (arena, walls, bomb, HUD, results screen), adds the network objects + lobby code field to
    /// TitleScreenScene, and puts both scenes in the Build Settings. Safe to run again.
    /// </summary>
    public static class FuseFrenzyBuilder
    {
        const string TitleScenePath = "Assets/Scenes/TitleScreenScene.unity";
        const string GameScenePath = "Assets/Scenes/GameScene.unity";
        const string PrefabDir = "Assets/Prefabs";
        const string AnimDir = "Assets/Animations";
        const string NetworkPrefabsPath = "Assets/DefaultNetworkPrefabs.asset";

        static readonly string[] ColorNames = { "Red", "Blue", "Green", "Yellow" };
        static Material _spriteMaterial;

        // =====================================================================
        [MenuItem("FuseFrenzy/Build Scenes And Prefabs")]
        public static void BuildAll()
        {
            if (TMP_Settings.instance == null || TMP_Settings.defaultFontAsset == null)
            {
                EditorUtility.DisplayDialog("TextMeshPro resources missing",
                    "Import them first: Window > TextMeshPro > Import TMP Essential Resources.\nThen run this menu item again.", "OK");
                return;
            }
            if (File.Exists(GameScenePath) &&
                !EditorUtility.DisplayDialog("Rebuild GameScene?",
                    "GameScene.unity already exists and will be replaced (prefabs and animations are replaced too).", "Rebuild", "Cancel"))
                return;
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            try
            {
                Step("Importing sprites", 0.05f);
                ConfigureSprites();

                Step("Animations", 0.2f);
                var controllers = BuildAnimations(out var bombController, out var explosionController);

                Step("Prefabs", 0.4f);
                var idles = ColorNames.Select(c => Spr(c.ToLower() + "_idle")).ToArray();
                var explosionPrefab = BuildExplosionPrefab(explosionController);
                var pickupPrefab = BuildPickupPrefab();
                var playerPrefab = BuildPlayerPrefab(controllers, idles);
                RegisterNetworkPrefab(playerPrefab);
                RegisterNetworkPrefab(pickupPrefab);
                AssetDatabase.SaveAssets();

                Step("GameScene", 0.6f);
                BuildGameScene(bombController, explosionPrefab, pickupPrefab);

                Step("TitleScreenScene", 0.85f);
                PatchTitleScene(playerPrefab);

                EditorBuildSettings.scenes = new[]
                {
                    new EditorBuildSettingsScene(TitleScenePath, true),
                    new EditorBuildSettingsScene(GameScenePath, true)
                };

                AssetDatabase.SaveAssets();
                AssetDatabase.Refresh();
                EditorUtility.ClearProgressBar();
                Debug.Log("[FuseFrenzy] Build finished. Open TitleScreenScene and press Play.");
                EditorUtility.DisplayDialog("Done", "GameScene, prefabs and animations are built, and TitleScreenScene was updated.\n\nOpen TitleScreenScene and press Play.", "OK");
            }
            catch (Exception e)
            {
                EditorUtility.ClearProgressBar();
                Debug.LogError("[FuseFrenzy] Build failed: " + e);
                EditorUtility.DisplayDialog("Build failed", e.Message + "\n\n(see the Console for details)", "OK");
            }
        }

        static void Step(string what, float t) => EditorUtility.DisplayProgressBar("FuseFrenzy builder", what, t);

        // =====================================================================
        // sprite lookup + import settings
        // =====================================================================
        static string PathOf(string name)
        {
            foreach (var guid in AssetDatabase.FindAssets(name + " t:Texture2D"))
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                if (p.StartsWith("Assets/") && Path.GetFileNameWithoutExtension(p) == name) return p;
            }
            throw new Exception($"Sprite '{name}' was not found in the project.");
        }

        static Sprite Spr(string name)
        {
            string p = PathOf(name);
            var s = AssetDatabase.LoadAllAssetsAtPath(p).OfType<Sprite>().FirstOrDefault();
            if (s == null) throw new Exception($"'{name}' is not imported as a Sprite.");
            return s;
        }

        static void ConfigureSprite(string name, int ppu = 100, bool tiled = false, int border = 0)
        {
            var ti = (TextureImporter)AssetImporter.GetAtPath(PathOf(name));
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = ppu;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.filterMode = FilterMode.Bilinear;
            ti.wrapMode = tiled ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;

            var settings = new TextureImporterSettings();
            ti.ReadTextureSettings(settings);
            settings.spriteMeshType = tiled ? SpriteMeshType.FullRect : SpriteMeshType.Tight;
            settings.spriteBorder = new Vector4(border, border, border, border);
            ti.SetTextureSettings(settings);
            ti.spriteBorder = new Vector4(border, border, border, border);
            ti.SaveAndReimport();
        }

        static void ConfigureSprites()
        {
            // new buttons: plain single sprites
            foreach (var n in new[] { "button_start_normal", "button_start_hover", "button_start_pressed", "button_start_disabled",
                                      "button_leave_normal", "button_leave_hover", "button_leave_pressed" })
                ConfigureSprite(n);

            // floor + danger tile: tiled draw mode needs Full Rect + repeat. 128 ppu = 2 world units per tile.
            ConfigureSprite("floor_tile", 128, tiled: true);
            ConfigureSprite("danger_tile", 128, tiled: true);

            // stretchable UI (9-slice borders)
            ConfigureSprite("panel", 100, false, 72);
            ConfigureSprite("input_field", 100, false, 36);
        }

        static void ApplyMaterial(Renderer r)
        {
            if (_spriteMaterial == null)
                _spriteMaterial = AssetDatabase.LoadAssetAtPath<Material>(
                    "Packages/com.unity.render-pipelines.universal/Runtime/Materials/Sprite-Lit-Default.mat");
            if (_spriteMaterial != null) r.sharedMaterial = _spriteMaterial;
        }

        // =====================================================================
        // animations
        // =====================================================================
        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        static AnimationClip MakeClip(string name, Sprite[] frames, float fps, bool loop)
        {
            var clip = new AnimationClip { name = name, frameRate = fps };
            var keys = new List<ObjectReferenceKeyframe>();
            for (int i = 0; i < frames.Length; i++)
                keys.Add(new ObjectReferenceKeyframe { time = i / fps, value = frames[i] });
            // closing key: gives the last frame its duration (and makes loops seamless)
            keys.Add(new ObjectReferenceKeyframe { time = frames.Length / fps, value = loop ? frames[0] : frames[frames.Length - 1] });

            var binding = EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite");
            AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());

            var s = AnimationUtility.GetAnimationClipSettings(clip);
            s.loopTime = loop;
            AnimationUtility.SetAnimationClipSettings(clip, s);

            string path = $"{AnimDir}/{name}.anim";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(clip, path);
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        }

        static AnimatorController MakeController(string name, AnimationClip main, AnimationClip walk = null)
        {
            string path = $"{AnimDir}/{name}.controller";
            AssetDatabase.DeleteAsset(path);
            var c = AnimatorController.CreateAnimatorControllerAtPath(path);
            var sm = c.layers[0].stateMachine;

            var first = sm.AddState(walk == null ? "Play" : "Idle");
            first.motion = main;
            sm.defaultState = first;

            if (walk != null)
            {
                c.AddParameter("IsMoving", AnimatorControllerParameterType.Bool);
                var w = sm.AddState("Walk");
                w.motion = walk;

                var toWalk = first.AddTransition(w);
                toWalk.hasExitTime = false; toWalk.duration = 0f;
                toWalk.AddCondition(AnimatorConditionMode.If, 0f, "IsMoving");

                var toIdle = w.AddTransition(first);
                toIdle.hasExitTime = false; toIdle.duration = 0f;
                toIdle.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsMoving");
            }
            return c;
        }

        static AnimatorController[] BuildAnimations(out AnimatorController bomb, out AnimatorController explosion)
        {
            EnsureFolder(AnimDir);

            var players = new AnimatorController[4];
            for (int i = 0; i < 4; i++)
            {
                string c = ColorNames[i], lc = c.ToLower();
                var idle = MakeClip($"{c}_Idle", new[] { Spr($"{lc}_idle") }, 4f, true);
                var walk = MakeClip($"{c}_Walk", Enumerable.Range(0, 4).Select(f => Spr($"{lc}_walk_{f}")).ToArray(), 10f, true);
                players[i] = MakeController($"Player_{c}", idle, walk);
            }

            var fuse = MakeClip("Bomb_Fuse", Enumerable.Range(0, 4).Select(f => Spr($"bomb_fuse_{f}")).ToArray(), 10f, true);
            bomb = MakeController("Bomb", fuse);

            var boom = MakeClip("Explosion", Enumerable.Range(0, 6).Select(f => Spr($"explosion_{f}")).ToArray(), 14f, false);
            explosion = MakeController("Explosion", boom);
            return players;
        }

        // =====================================================================
        // serialized-field helpers (the scripts use private [SerializeField] fields)
        // =====================================================================
        static SerializedProperty Prop(Object target, SerializedObject so, string field)
        {
            var p = so.FindProperty(field);
            if (p == null) throw new Exception($"Field '{field}' not found on {target.GetType().Name}.");
            return p;
        }

        static void SetRef(Object target, string field, Object value)
        {
            var so = new SerializedObject(target);
            Prop(target, so, field).objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetRefs(Object target, string field, Object[] values)
        {
            var so = new SerializedObject(target);
            var p = Prop(target, so, field);
            p.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) p.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetInt(Object target, string field, int value)
        {
            var so = new SerializedObject(target);
            Prop(target, so, field).intValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        static GameObject SavePrefab(GameObject go, string name)
        {
            EnsureFolder(PrefabDir);
            var asset = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
            Object.DestroyImmediate(go);
            return asset;
        }

        static SpriteRenderer AddSprite(GameObject go, Sprite sprite, int order)
        {
            var sr = go.AddComponent<SpriteRenderer>();
            ApplyMaterial(sr);
            sr.sprite = sprite;
            sr.sortingOrder = order;
            return sr;
        }

        static GameObject Child(Transform parent, string name, Vector3? pos = null, float scale = 1f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos ?? Vector3.zero;
            go.transform.localScale = new Vector3(scale, scale, 1f);
            return go;
        }

        // =====================================================================
        // prefabs
        // =====================================================================
        static GameObject BuildPlayerPrefab(AnimatorController[] controllers, Sprite[] idles)
        {
            var root = new GameObject("Player");

            var rb = root.AddComponent<Rigidbody2D>();
            rb.gravityScale = 0f;
            rb.freezeRotation = true;
            var col = root.AddComponent<CircleCollider2D>();
            col.radius = 0.42f;

            root.AddComponent<NetworkObject>();
            root.AddComponent<ClientNetworkTransform>();
            var state = root.AddComponent<PlayerState>();
            root.AddComponent<PlayerController>();
            root.AddComponent<PlayerAbilities>();
            var anim = root.AddComponent<PlayerAnimator>();

            var visual = Child(root.transform, "Visual");
            var body = Child(visual.transform, "Body", null, 0.55f);
            var bodySr = AddSprite(body, idles[0], 10);
            var animator = body.AddComponent<Animator>();
            animator.runtimeAnimatorController = controllers[0];

            var bubble = Child(visual.transform, "ShieldBubble", null, 0.55f);
            AddSprite(bubble, Spr("shield_bubble"), 11);
            bubble.SetActive(false);

            SetRef(state, "visualRoot", visual);
            SetRef(state, "bodyRenderer", bodySr);
            SetRef(state, "animator", animator);
            SetRef(state, "shieldBubble", bubble);
            SetRef(state, "bodyCollider", col);
            SetRefs(state, "colorControllers", controllers);
            SetRefs(state, "idleSprites", idles);

            SetRef(anim, "animator", animator);
            SetRef(anim, "sprite", bodySr);

            return SavePrefab(root, "Player");
        }

        static GameObject BuildPickupPrefab()
        {
            var root = new GameObject("Pickup");
            root.AddComponent<NetworkObject>();
            var pickup = root.AddComponent<Pickup>();

            var visual = Child(root.transform, "Sprite", null, 0.7f);
            var sr = AddSprite(visual, Spr("pickup_dash"), 5);

            SetRef(pickup, "spriteRenderer", sr);
            SetRef(pickup, "speedSprite", Spr("pickup_dash"));
            SetRef(pickup, "shieldSprite", Spr("pickup_shield"));
            return SavePrefab(root, "Pickup");
        }

        static GameObject BuildExplosionPrefab(AnimatorController controller)
        {
            var root = new GameObject("Explosion");
            AddSprite(root, Spr("explosion_0"), 30);
            var animator = root.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            root.AddComponent<ExplosionEffect>();
            return SavePrefab(root, "Explosion");
        }

        static void RegisterNetworkPrefab(GameObject prefab)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            if (list == null) { Debug.LogWarning("[FuseFrenzy] " + NetworkPrefabsPath + " not found - add the prefabs to your NetworkPrefabsList by hand."); return; }
            if (list.PrefabList.Any(p => p.Prefab == prefab)) return;
            list.Add(new NetworkPrefab { Prefab = prefab });
            EditorUtility.SetDirty(list);
            AssetDatabase.SaveAssetIfDirty(list);
        }

        // =====================================================================
        // GameScene
        // =====================================================================
        static void BuildGameScene(AnimatorController bombController, GameObject explosionPrefab, GameObject pickupPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // save first: Netcode derives in-scene NetworkObject IDs from the saved scene
            EditorSceneManager.SaveScene(scene, GameScenePath);

            // ---- camera + light
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(0f, 0f, -10f);
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 8.5f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color32(20, 24, 46, 255);
            camGo.AddComponent<AudioListener>();
            cam.GetUniversalAdditionalCameraData();

            var lightGo = new GameObject("Global Light 2D");
            var light = lightGo.AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Global;
            light.intensity = 1f;

            // ---- arena
            var arena = new GameObject("Arena").transform;
            var danger = MakeTiled("DangerZone", arena, Spr("danger_tile"), new Vector2(48f, 28f), -20);
            var floor = MakeTiled("Floor", arena, Spr("floor_tile"), new Vector2(17f, 17f), -10);

            var walls = new GameObject("Walls").transform;
            var wallSprite = Spr("wall_segment");
            MakeWall("Wall_Center", walls, wallSprite, new Vector2(0f, 0f), 0f);
            MakeWall("Wall_Left", walls, wallSprite, new Vector2(-2.8f, 0f), 90f);
            MakeWall("Wall_Right", walls, wallSprite, new Vector2(2.8f, 0f), 90f);

            // ---- spawn points (slot i = colour i: Red, Blue, Green, Yellow; all inside the smallest arena)
            var spawnRoot = new GameObject("SpawnPoints");
            var spawnPositions = new[] { new Vector3(-2.6f, 2.6f), new Vector3(2.6f, 2.6f), new Vector3(-2.6f, -2.6f), new Vector3(2.6f, -2.6f) };
            var spawnTransforms = new Transform[4];
            for (int i = 0; i < 4; i++)
                spawnTransforms[i] = Child(spawnRoot.transform, "Spawn_" + ColorNames[i], spawnPositions[i]).transform;
            var spawns = spawnRoot.AddComponent<SpawnPointManager>();
            SetRefs(spawns, "points", spawnTransforms);

            // ---- bomb (in-scene NetworkObject)
            var bombGo = new GameObject("Bomb");
            bombGo.transform.localScale = new Vector3(0.4f, 0.4f, 1f);
            var bombSr = AddSprite(bombGo, Spr("bomb_fuse_0"), 20);
            var bombAnimator = bombGo.AddComponent<Animator>();
            bombAnimator.runtimeAnimatorController = bombController;
            bombGo.AddComponent<NetworkObject>();
            var carrier = bombGo.AddComponent<BombCarrier>();
            var fuse = bombGo.AddComponent<BombFuse>();
            var pass = bombGo.AddComponent<BombPassTrigger>();
            SetRef(carrier, "bombRenderer", bombSr);
            SetRef(fuse, "animator", bombAnimator);
            SetRef(fuse, "bombRenderer", bombSr);
            SetRef(fuse, "carrier", carrier);
            SetRef(pass, "bomb", carrier);

            // ---- game systems (in-scene NetworkObject)
            var sys = new GameObject("GameSystems");
            sys.AddComponent<NetworkObject>();
            var gm = sys.AddComponent<GameManager>();
            var shrinker = sys.AddComponent<ArenaShrinker>();
            var spawner = sys.AddComponent<PickupSpawner>();
            SetRef(shrinker, "floorRenderer", floor);
            SetRef(spawner, "pickupPrefab", pickupPrefab.GetComponent<Pickup>());
            SetRef(spawner, "arena", shrinker);
            SetRef(gm, "bomb", carrier);
            SetRef(gm, "fuse", fuse);
            SetRef(gm, "arena", shrinker);
            SetRef(gm, "pickups", spawner);
            SetRef(gm, "spawns", spawns);
            SetRef(gm, "explosionPrefab", explosionPrefab.GetComponent<ExplosionEffect>());

            new GameObject("AudioManager").AddComponent<AudioManager>();

            BuildHud();

            // ---- save, reload (lets Netcode compute the NetworkObject IDs), save again
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, GameScenePath);
            scene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Single);
            foreach (var no in Object.FindObjectsByType<NetworkObject>()) EditorUtility.SetDirty(no);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, GameScenePath);
        }

        static SpriteRenderer MakeTiled(string name, Transform parent, Sprite sprite, Vector2 size, int order)
        {
            var go = Child(parent, name);
            var sr = AddSprite(go, sprite, order);
            sr.drawMode = SpriteDrawMode.Tiled;
            sr.tileMode = SpriteTileMode.Continuous;
            sr.size = size;
            return sr;
        }

        static void MakeWall(string name, Transform parent, Sprite sprite, Vector2 pos, float angle)
        {
            var go = Child(parent, name, (Vector3)pos, 0.5f);
            go.transform.localRotation = Quaternion.Euler(0f, 0f, angle);
            AddSprite(go, sprite, 0);
            var box = go.AddComponent<BoxCollider2D>();
            box.size = new Vector2(4.9f, 0.96f);   // matches the visible stone slab (local units)
            box.offset = new Vector2(0f, 0.04f);
        }

        // =====================================================================
        // UI helpers
        // =====================================================================
        static readonly Vector2 Mid = new Vector2(0.5f, 0.5f);

        static RectTransform Rect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = anchorMin; rt.anchorMax = anchorMax; rt.pivot = pivot;
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            return rt;
        }

        static RectTransform Centered(string name, Transform parent, Vector2 pos, Vector2 size) => Rect(name, parent, Mid, Mid, Mid, pos, size);

        static Image AddImage(RectTransform rt, Sprite sprite, bool sliced = false, float ppuMultiplier = 1f)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            if (sliced) { img.type = Image.Type.Sliced; img.pixelsPerUnitMultiplier = ppuMultiplier; }
            return img;
        }

        static TextMeshProUGUI AddText(RectTransform rt, string text, float size, TextAlignmentOptions align, Color? color = null, bool bold = false)
        {
            var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
            t.text = text;
            t.fontSize = size;
            t.alignment = align;
            t.color = color ?? Color.white;
            t.raycastTarget = false;
            if (bold) t.fontStyle = FontStyles.Bold;
            return t;
        }

        static Button AddButton(RectTransform rt, Sprite normal, Sprite hover, Sprite pressed, Sprite disabled = null)
        {
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = normal;
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.transition = Selectable.Transition.SpriteSwap;
            btn.spriteState = new SpriteState
            {
                highlightedSprite = hover,
                selectedSprite = hover,
                pressedSprite = pressed,
                disabledSprite = disabled != null ? disabled : normal
            };
            btn.navigation = new Navigation { mode = Navigation.Mode.None };
            return btn;
        }

        static Button LabeledButton(string name, Transform parent, Vector2 pos, Vector2 size, string sprites, string disabledSprite = null)
        {
            var rt = Centered(name, parent, pos, size);
            return AddButton(rt, Spr(sprites + "_normal"), Spr(sprites + "_hover"), Spr(sprites + "_pressed"),
                             disabledSprite != null ? Spr(disabledSprite) : null);
        }

        static GameObject MakeCanvas(string name, int sortOrder)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster)) { layer = 5 };
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            return go;
        }

        // =====================================================================
        // HUD (lobby panel, player list, in-game panel, results screen)
        // =====================================================================
        static void BuildHud()
        {
            var es = new GameObject("EventSystem", typeof(EventSystem));
            es.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();

            var canvasGo = MakeCanvas("HUD Canvas", 0);
            var canvas = canvasGo.transform;

            var panelSprite = Spr("panel");
            var gold = new Color32(255, 205, 70, 255);
            var soft = new Color32(205, 214, 245, 255);
            var chipSprites = ColorNames.Select(c => Spr("chip_" + c.ToLower())).ToArray();

            // ---------- player list (top-left, always visible)
            var list = Rect("PlayerList", canvas, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(30, -30), new Vector2(470, 4 * 76));
            var rows = new RectTransform[4];
            var rowParts = new (Image chip, TextMeshProUGUI name, TextMeshProUGUI wins, GameObject bomb, GameObject shield, GameObject skull)[4];
            for (int i = 0; i < 4; i++)
            {
                var row = Rect("Row_" + ColorNames[i], list, new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, 1), new Vector2(0, -i * 76), new Vector2(470, 68));
                rows[i] = row;
                AddImage(row, panelSprite, true, 4f).color = new Color(1f, 1f, 1f, 0.92f);

                var left = new Vector2(0, 0.5f);
                var chip = AddImage(Rect("Chip", row, left, left, left, new Vector2(14, 0), new Vector2(48, 48)), chipSprites[i]);
                var nameT = AddText(Rect("Name", row, left, left, left, new Vector2(76, 0), new Vector2(250, 40)), ColorNames[i], 28, TextAlignmentOptions.MidlineLeft);
                var winsT = AddText(Rect("Wins", row, left, left, left, new Vector2(326, 0), new Vector2(90, 30)), "", 20, TextAlignmentOptions.MidlineLeft, soft);

                GameObject Icon(string n, string sprite)
                {
                    var rt = Rect(n, row, left, left, left, new Vector2(418, 0), new Vector2(40, 40));
                    AddImage(rt, Spr(sprite));
                    rt.gameObject.SetActive(false);
                    return rt.gameObject;
                }
                rowParts[i] = (chip, nameT, winsT, Icon("BombIcon", "icon_bomb"), Icon("ShieldIcon", "icon_shield"), Icon("SkullIcon", "icon_skull"));
            }

            // ---------- lobby panel
            var lobby = Centered("LobbyPanel", canvas, Vector2.zero, new Vector2(800, 480));
            AddImage(lobby, panelSprite, true, 2f);
            AddText(Centered("Title", lobby, new Vector2(0, 180), new Vector2(700, 70)), "LOBBY", 56, TextAlignmentOptions.Center, gold, true);
            var lobbyCode = AddText(Centered("LobbyCode", lobby, new Vector2(0, 95), new Vector2(740, 70)), "Lobby code: -------", 46, TextAlignmentOptions.Center, Color.white, true);
            var lobbyStatus = AddText(Centered("Status", lobby, new Vector2(0, 15), new Vector2(740, 80)), "Connecting...", 30, TextAlignmentOptions.Center, soft);
            var startButton = LabeledButton("StartButton", lobby, new Vector2(-200, -150), new Vector2(340, 113), "button_start", "button_start_disabled");
            var leaveLobby = LabeledButton("LeaveButton", lobby, new Vector2(200, -150), new Vector2(340, 113), "button_leave");

            // ---------- in-game panel
            var inGame = Rect("InGamePanel", canvas, Vector2.zero, Vector2.one, Mid, Vector2.zero, Vector2.zero);
            var top = new Vector2(0.5f, 1f);
            var roundText = AddText(Rect("Round", inGame, top, top, top, new Vector2(0, -24), new Vector2(500, 56)), "Round 1", 44, TextAlignmentOptions.Center, Color.white, true);
            var carrierText = AddText(Rect("Carrier", inGame, top, top, top, new Vector2(0, -84), new Vector2(900, 50)), "", 36, TextAlignmentOptions.Center);
            var barBg = Rect("FuseBar", inGame, top, top, top, new Vector2(0, -145), new Vector2(720, 76));
            AddImage(barBg, Spr("fuse_bar_background"));
            var fillImg = AddImage(Centered("Fill", barBg, Vector2.zero, new Vector2(680, 50)), Spr("fuse_bar_fill"));
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = 0;
            fillImg.fillAmount = 1f;
            var fuseText = AddText(Centered("FuseText", barBg, Vector2.zero, new Vector2(720, 76)), "", 36, TextAlignmentOptions.Center, Color.white, true);
            var countdown = AddText(Centered("Countdown", inGame, Vector2.zero, new Vector2(800, 300)), "", 240, TextAlignmentOptions.Center, Color.white, true);
            inGame.gameObject.SetActive(false);

            // ---------- results panel
            var results = Centered("ResultsPanel", canvas, Vector2.zero, new Vector2(980, 760));
            AddImage(results, panelSprite, true, 2f);
            var crown = AddImage(Centered("Crown", results, new Vector2(0, 290), new Vector2(150, 150)), Spr("icon_crown"));
            var title = AddText(Centered("Title", results, new Vector2(0, 170), new Vector2(900, 100)), "Winner", 72, TextAlignmentOptions.Center, Color.white, true);
            var board = AddText(Centered("Scoreboard", results, new Vector2(0, 10), new Vector2(700, 240)), "", 48, TextAlignmentOptions.Center);
            var waiting = AddText(Centered("Waiting", results, new Vector2(-210, -290), new Vector2(400, 60)), "Waiting for the host...", 34, TextAlignmentOptions.Center, soft);
            var playAgain = LabeledButton("PlayAgainButton", results, new Vector2(-210, -290), new Vector2(340, 113), "button_playagain");
            var leaveResults = LabeledButton("LeaveButton", results, new Vector2(210, -290), new Vector2(340, 113), "button_leave");
            results.gameObject.SetActive(false);

            // ---------- controllers live on the (always active) canvas
            var hud = canvasGo.AddComponent<HudController>();
            SetRef(hud, "lobbyPanel", lobby.gameObject);
            SetRef(hud, "inGamePanel", inGame.gameObject);
            SetRef(hud, "lobbyCodeText", lobbyCode);
            SetRef(hud, "lobbyStatusText", lobbyStatus);
            SetRef(hud, "startButton", startButton);
            SetRef(hud, "leaveButton", leaveLobby);
            SetRef(hud, "roundText", roundText);
            SetRef(hud, "countdownText", countdown);
            SetRef(hud, "carrierText", carrierText);
            SetRef(hud, "fuseText", fuseText);
            SetRef(hud, "fuseFill", fillImg);
            SetRefs(hud, "chipSprites", chipSprites);

            var hudSo = new SerializedObject(hud);
            var rowsProp = hudSo.FindProperty("rows");
            rowsProp.arraySize = 4;
            for (int i = 0; i < 4; i++)
            {
                var e = rowsProp.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("root").objectReferenceValue = rows[i].gameObject;
                e.FindPropertyRelative("chip").objectReferenceValue = rowParts[i].chip;
                e.FindPropertyRelative("nameText").objectReferenceValue = rowParts[i].name;
                e.FindPropertyRelative("winsText").objectReferenceValue = rowParts[i].wins;
                e.FindPropertyRelative("bombIcon").objectReferenceValue = rowParts[i].bomb;
                e.FindPropertyRelative("shieldIcon").objectReferenceValue = rowParts[i].shield;
                e.FindPropertyRelative("skullIcon").objectReferenceValue = rowParts[i].skull;
            }
            hudSo.ApplyModifiedPropertiesWithoutUndo();

            var res = canvasGo.AddComponent<ResultsScreen>();
            SetRef(res, "panel", results.gameObject);
            SetRef(res, "titleText", title);
            SetRef(res, "crownIcon", crown);
            SetRef(res, "scoreboardText", board);
            SetRef(res, "playAgainButton", playAgain);
            SetRef(res, "waitingText", waiting);
            SetRef(res, "leaveButton", leaveResults);
        }

        // =====================================================================
        // TitleScreenScene: network objects + lobby code field
        // =====================================================================
        static void PatchTitleScene(GameObject playerPrefab)
        {
            var scene = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Single);

            // Already set up (first run, or you edited the menu yourself): leave the title scene exactly as it is.
            if (Object.FindAnyObjectByType<NetworkManager>() != null && Object.FindAnyObjectByType<ConnectionMenu>() != null)
            {
                Debug.Log("[FuseFrenzy] TitleScreenScene already has NetworkManager + ConnectionMenu - left unchanged.");
                return;
            }

            // ---- NetworkManager + UnityTransport + ConnectionManager
            var nm = Object.FindAnyObjectByType<NetworkManager>();
            if (nm == null)
            {
                var go = new GameObject("NetworkManager");
                var transport = go.AddComponent<UnityTransport>();
                nm = go.AddComponent<NetworkManager>();
                nm.NetworkConfig.NetworkTransport = transport;
            }
            if (nm.NetworkConfig.NetworkTransport == null) nm.NetworkConfig.NetworkTransport = nm.GetComponent<UnityTransport>();
            nm.NetworkConfig.PlayerPrefab = playerPrefab;
            nm.NetworkConfig.EnableSceneManagement = true;

            var defaultList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(NetworkPrefabsPath);
            if (defaultList != null && !nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(defaultList))
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(defaultList);
            EditorUtility.SetDirty(nm);

            if (nm.GetComponent<ConnectionManager>() == null) nm.gameObject.AddComponent<ConnectionManager>();

            // ---- lobby code field + status text under the existing buttons
            var canvas = Object.FindAnyObjectByType<Canvas>();
            if (canvas == null) throw new Exception("No Canvas found in TitleScreenScene.");

            var existingInput = canvas.GetComponentInChildren<TMP_InputField>(true);
            TMP_InputField input = existingInput;
            if (input == null)
            {
                var res = new TMP_DefaultControls.Resources { inputField = Spr("input_field") };
                var go = TMP_DefaultControls.CreateInputField(res);
                go.name = "CodeInput";
                go.layer = 5;
                var rt = (RectTransform)go.transform;
                rt.SetParent(canvas.transform, false);
                rt.anchorMin = rt.anchorMax = rt.pivot = Mid;
                rt.anchoredPosition = new Vector2(0f, -245f);
                rt.sizeDelta = new Vector2(250f, 34f);

                var img = go.GetComponent<Image>();
                img.sprite = Spr("input_field");
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 3f;

                input = go.GetComponent<TMP_InputField>();
                input.characterLimit = 15;
                input.textComponent.fontSize = 18;
                input.textComponent.color = Color.white;
                input.textComponent.alignment = TextAlignmentOptions.Center;
                var placeholder = (TMP_Text)input.placeholder;
                placeholder.text = "LOBBY CODE";
                placeholder.fontSize = 16;
                placeholder.color = new Color(0.65f, 0.7f, 0.85f, 0.8f);
                placeholder.alignment = TextAlignmentOptions.Center;
            }

            TMP_Text status = null;
            var statusT = canvas.transform.Find("StatusText");
            if (statusT == null)
            {
                var rt = Centered("StatusText", canvas.transform, new Vector2(0f, -274f), new Vector2(520f, 20f));
                status = AddText(rt, "", 13, TextAlignmentOptions.Center, new Color32(235, 240, 255, 255));
            }
            else status = statusT.GetComponent<TMP_Text>();

            // ---- ConnectionMenu
            var menu = Object.FindAnyObjectByType<ConnectionMenu>();
            if (menu == null) menu = new GameObject("MenuController").AddComponent<ConnectionMenu>();
            SetRef(menu, "hostButton", FindButton("HostButton"));
            SetRef(menu, "joinButton", FindButton("JoinButton"));
            SetRef(menu, "quitButton", FindButton("QuitButton"));
            SetRef(menu, "codeInput", input);
            SetRef(menu, "statusText", status);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, TitleScenePath);
        }

        static Button FindButton(string name)
        {
            var go = GameObject.Find(name);
            if (go == null) throw new Exception($"'{name}' was not found in TitleScreenScene.");
            return go.GetComponent<Button>();
        }
    }
}
#endif
