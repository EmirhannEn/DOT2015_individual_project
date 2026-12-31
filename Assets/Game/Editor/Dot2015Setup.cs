using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// Wires the course scripts to the tilemap level in the open scene.
// Menu: Tools > DOT2015
public static class Dot2015Setup
{
    private const string Dir = "Assets/Game/";
    private const string Pre = Dir + "Prefabs/";
    private const string Ani = Dir + "Animations/";
    private const string Chars = Dir + "Art/Kenney/tilemap-characters_packed.png";
    private const string Tiles = Dir + "Art/Kenney/tilemap_packed.png";
    private const string CharLayer = "Characters";
    private const string RootName = "DOT2015_Game";
    private static readonly string[] DecorWords =
        { "background", "back", "bg", "decor", "dekor", "arka", "cloud", "bulut", "sky", "water", "foreground" };

    // ---------------------------------------------------------------- SETUP
    [MenuItem("Tools/DOT2015/1 - Set up game in open scene")]
    public static void Setup()
    {
        if (Application.isPlaying) { Info("Önce Play modundan çık."); return; }
        if (Resources.Load("TMP Settings") == null)
        {
            AssetDatabase.ImportPackage(Path.GetFullPath("Packages/com.unity.ugui") + "/Package Resources/TMP Essential Resources.unitypackage", false);
            Info("TMP Essentials import edildi. Menüyü bir kez daha çalıştır.");
            return;
        }

        Scene scene = SceneManager.GetActiveScene();
        List<Tilemap> ground = FindGround(scene);
        if (ground.Count == 0)
        {
            Info("Açık sahnede dolu bir Tilemap bulunamadı. Level sahneni aç ya da zemin Tilemap'ini Hierarchy'de seçip tekrar dene.");
            return;
        }

        // Save, then keep a backup copy of the untouched level.
        if (!EditorSceneManager.SaveScene(scene)) return;
        scene = SceneManager.GetActiveScene();
        Folder("Prefabs"); Folder("Animations");
        Directory.CreateDirectory("Backup");
        string backup = "Backup/" + scene.name + "_original.unity";
        if (!File.Exists(backup)) File.Copy(scene.path, backup);

        // Running the tool again replaces only what it made before.
        GameObject old = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName);
        if (old != null) Object.DestroyImmediate(old);
        Transform root = new GameObject(RootName).transform;

        AddTag("Enemy");
        int groundLayer = AddLayer("Ground");
        int enemyLayer = AddLayer("Enemy");
        if (groundLayer < 0 || enemyLayer < 0) { Info("Boş Layer kalmamış; Ground ve Enemy layer'larını elle ekle."); return; }

        FixInputActions();
        ImportSprites();
        SetupGround(ground, groundLayer);
        MakePrefabs(groundLayer, enemyLayer);

        // --- Level measurements
        var level = new Level(ground);
        TilemapRenderer front = All<TilemapRenderer>(scene)
            .OrderBy(r => SortingLayer.GetLayerValueFromID(r.sortingLayerID)).ThenBy(r => r.sortingOrder).Last();

        List<int> spots = Enumerable.Range(level.MinX, level.Width).Where(x => level.Surface(x).HasValue).ToList();
        if (spots.Count < 10) { Info("Zeminde oyuncunun durabileceği yeterli yer bulunamadı. Doğru Tilemap'i seçtiğinden emin ol."); return; }
        int startX = spots.FirstOrDefault(x => x >= level.MinX + 2 && level.Flat(x, 1));
        if (!spots.Contains(startX)) startX = spots[0];
        int goalX = spots.LastOrDefault(x => x <= level.MaxX - 2 && x > startX && level.Flat(x, 1));
        if (!spots.Contains(goalX) || goalX <= startX) goalX = spots[spots.Count - 1];

        // If the level has a flag pole tile, that column is the goal.
        int? pole = level.ColumnOf("tilemap_packed_111");
        if (pole.HasValue) goalX = pole.Value;

        // --- Spawn point and player
        Transform spawn = new GameObject("SpawnPoint").transform;
        spawn.SetParent(root);
        spawn.position = level.Above(startX, 0.75f);

        // The "Circle" was the stand-in for the player: spawn there and hide it.
        GameObject stand = scene.GetRootGameObjects().FirstOrDefault(g => g.name == "Circle");
        if (stand != null)
        {
            spawn.position = new Vector3(stand.transform.position.x, spawn.position.y, 0f);
            stand.SetActive(false);
        }

        PlayerController existing = All<PlayerController>(scene).FirstOrDefault();
        GameObject player;
        if (existing != null)
        {
            player = existing.gameObject; // Your own player: keep it, fill in only what is missing.
            CompletePlayer(player, groundLayer);
        }
        else
        {
            player = Place("Player", root, spawn.position, front);
        }

        // --- Coins, enemies, goal
        if (!All<Coin>(scene).Any())
        {
            Transform coins = Group("Coins", root);
            for (int x = startX + 5; x < goalX - 2; x += 4)
                if (level.Surface(x).HasValue) Place("Coin", coins, level.Above(x, 1.5f), front);
        }
        if (!All<Erlik>(scene).Any())
        {
            Transform enemies = Group("Enemies", root);
            for (int x = startX + 35; x < goalX - 5; x += 12) // After the first pipes, away from the spawn point.
                for (int i = 0; i < 8; i++)
                    if (x + i < goalX - 4 && level.Flat(x + i, 2))
                    {
                        Place("Erlik", enemies, level.Above(x + i, 0.7f), front);
                        break;
                    }
        }
        if (!All<Goal>(scene).Any())
        {
            // Tall and a little wider than the pole, so nobody can jump over it.
            GameObject goal = PrefabUtility.InstantiatePrefab(Load<GameObject>(Pre + "Goal.prefab"), root) as GameObject;
            goal.transform.position = new Vector3(level.CenterX(goalX), level.Bottom + 15f, 0f);
            goal.GetComponent<BoxCollider2D>().size = new Vector2(1.6f, 30f);
        }

        // Invisible wall at the start of the level.
        var wall = new GameObject("LeftWall", typeof(BoxCollider2D));
        wall.layer = groundLayer;
        wall.transform.SetParent(root);
        wall.transform.position = new Vector3(level.Left - 0.5f, level.Bottom + 15f, 0f);
        wall.GetComponent<BoxCollider2D>().size = new Vector2(1f, 40f);
        wall.GetComponent<BoxCollider2D>().sharedMaterial = NoFriction();

        if (!All<KillZone>(scene).Any())
        {
            GameObject zone = PrefabUtility.InstantiatePrefab(Load<GameObject>(Pre + "KillZone.prefab"), root) as GameObject;
            zone.transform.position = new Vector3((level.Left + level.Right) / 2f, level.Bottom - 4f, 0f);
            zone.GetComponent<BoxCollider2D>().size = new Vector2(level.Right - level.Left + 60f, 2f);
        }

        // --- Game manager, camera, UI
        GameManager gm = All<GameManager>(scene).FirstOrDefault();
        if (gm == null)
        {
            gm = new GameObject("GameManager").AddComponent<GameManager>();
            gm.transform.SetParent(root);
        }
        SetIfEmpty(gm, "player", player.GetComponent<Rigidbody2D>());
        SetIfEmpty(gm, "spawnPoint", spawn);

        SetupCamera(scene, player.transform, level);
        if (!All<HUD>(scene).Any()) MakeUI(root, gm);
        if (!All<EventSystem>(scene).Any())
        {
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            es.transform.SetParent(root);
        }

        // The scene must be in the build list, or Play again cannot reload it.
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scene.path, true) }
            .Concat(EditorBuildSettings.scenes.Where(s => s.path != scene.path)).ToArray();

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Selection.activeGameObject = player;

        Info("Kurulum bitti.\nLevel uzunluğu: " + level.Width + " tile" +
             (level.Width < 100 ? "\n\nDİKKAT: Ödev en az 100 tile istiyor! Level'ı uzatıp bu menüyü tekrar çalıştır." : " (100+ şartı tamam)") +
             "\n\nŞimdi Play'e bas ve level'ı baştan sona oyna. Yanlış yerde duran coin/düşmanı Scene'de sürükleyebilirsin.");
    }

    // ---------------------------------------------------------------- BUILD
    [MenuItem("Tools/DOT2015/2 - Build for Windows")]
    public static void BuildWindows()
    {
        Build(BuildTargetGroup.Standalone, BuildTarget.StandaloneWindows64, "Builds/Windows/DOT2015Game.exe");
    }

    [MenuItem("Tools/DOT2015/3 - Build for WebGL")]
    public static void BuildWebGL()
    {
        PlayerSettings.WebGL.decompressionFallback = true;
        Build(BuildTargetGroup.WebGL, BuildTarget.WebGL, "Builds/WebGL");
    }

    private static void Build(BuildTargetGroup group, BuildTarget target, string path)
    {
        if (!BuildPipeline.IsBuildTargetSupported(group, target))
        {
            Info(target + " modülü kurulu değil. Unity Hub > Installs > dişli > Add modules'dan ekle.");
            return;
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        string scenePath = SceneManager.GetActiveScene().path;
        if (string.IsNullOrEmpty(scenePath)) { Info("Önce level sahneni aç ve kaydet."); return; }

        Directory.CreateDirectory(target == BuildTarget.WebGL ? path : Path.GetDirectoryName(path));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { scenePath }, locationPathName = path, targetGroup = group, target = target
        });
        if (report.summary.result == UnityEditor.Build.Reporting.BuildResult.Succeeded)
        {
            Info("Build hazır: " + path);
            if (target == BuildTarget.StandaloneWindows64) ZipWindowsBuild();
        }
        else Info("Build başarısız. Console'daki ilk kırmızı hataya bak.");
    }

    [MenuItem("Tools/DOT2015/5 - Zip Windows build")]
    public static void ZipWindowsBuild()
    {
        const string folder = "Builds/Windows", zip = "Builds/DOT2015_Game_Windows.zip";
        if (!File.Exists(folder + "/DOT2015Game.exe")) { Info("Önce Windows build al."); return; }
        if (File.Exists(zip)) File.Delete(zip);
        using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        {
            foreach (string file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                string name = file.Substring(folder.Length + 1).Replace('\\', '/');
                if (name.Contains("ButDontShipItWithYourGame")) continue; // Debug files, not part of the game.
                System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(archive, file, "DOT2015_Game/" + name);
            }
        }
        Info("Zip hazır: " + zip + " (" + new FileInfo(zip).Length / 1048576 + " MB)");
    }

    // ---------------------------------------------------------------- AUTO TEST
    // Plays the level with real key presses. Start Play mode first, then run this.
    private static double jumpUntil, nextJump, stuckSince, backUntil;
    private static float bestX;
    private static int lastLives;

    [MenuItem("Tools/DOT2015/4 - Auto-play test (in Play mode)")]
    public static void AutoPlay()
    {
        if (!Application.isPlaying) { Info("Önce Play'e bas."); return; }
        jumpUntil = nextJump = backUntil = 0;
        stuckSince = Time.timeAsDouble;
        bestX = float.MinValue;
        lastLives = GameManager.Instance.Lives;
        EditorApplication.update -= AutoStep;
        EditorApplication.update += AutoStep;
        Info("Otomatik test basladi. Dusman: " + GameObject.FindGameObjectsWithTag("Enemy").Length);
    }

    private static void AutoStep()
    {
        GameManager gm = Application.isPlaying ? GameManager.Instance : null;
        GameObject player = gm != null ? GameObject.FindWithTag("Player") : null;
        if (player == null || gm.IsGameOver)
        {
            EditorApplication.update -= AutoStep;
            if (Keyboard.current != null) InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
            if (player != null)
                Info("Otomatik test bitti: " + (gm.TimeLeft > 0f && gm.Lives > 0 ? "KAZANDI" : "KAYBETTI") + " x=" + player.transform.position.x +
                     " can=" + gm.Lives + " coin=" + gm.Coins + " kalan sure=" + gm.TimeLeft);
            return;
        }

        Bounds b = player.GetComponent<Collider2D>().bounds;
        double now = Time.timeAsDouble;
        int mask = LayerMask.GetMask("Ground", "Enemy");
        if (gm.Lives < lastLives)
        {
            Info("Can gitti, en uzak x=" + bestX);
            lastLives = gm.Lives;
            if (gm.Lives == 1)
            {
                // Last life: check the route itself, without enemies.
                GameObject[] left = GameObject.FindGameObjectsWithTag("Enemy");
                Info("Kalan dusman: " + left.Length + ", simdi dusmansiz deneniyor.");
                foreach (GameObject e in left) Object.Destroy(e);
            }
        }
        if (b.center.x > bestX + 0.2f) { bestX = b.center.x; stuckSince = now; }

        bool grounded = Physics2D.OverlapBox(new Vector2(b.center.x, b.min.y), new Vector2(0.6f, 0.1f), 0f, LayerMask.GetMask("Ground"));
        bool wall = Physics2D.Raycast(new Vector2(b.max.x + 0.05f, b.min.y + 0.3f), Vector2.right, 1.4f, mask);
        bool gap = !Physics2D.Raycast(new Vector2(b.max.x + 0.3f, b.min.y + 0.2f), Vector2.down, 6f, LayerMask.GetMask("Ground"));

        // A pipe is wider at the top: take a run-up instead of jumping from under its rim.
        float foot = Ahead(b, 0.3f), rim = Mathf.Min(Ahead(b, 1.5f), Mathf.Min(Ahead(b, 2.5f), Ahead(b, 3.5f)));
        bool pipe = foot < 6f && rim < foot - 0.3f && foot < rim + 1.6f;
        bool tooClose = pipe && grounded && rim < 2.2f;
        if (pipe) wall = !tooClose && rim < 3.1f;

        if (grounded && (wall || gap) && now > nextJump) { jumpUntil = now + 0.7; nextJump = now + 0.8; }
        if (now - stuckSince > 4 && now > backUntil + 2) backUntil = now + 0.8; // Step back and try again.

        var keys = new KeyboardState();
        keys.Set(now < backUntil || tooClose ? Key.A : Key.D, true);
        if (now < jumpUntil) keys.Set(Key.Space, true);
        InputSystem.QueueStateEvent(Keyboard.current, keys);
    }

    private static float Ahead(Bounds b, float height)
    {
        RaycastHit2D hit = Physics2D.Raycast(new Vector2(b.max.x + 0.02f, b.min.y + height), Vector2.right, 6f, LayerMask.GetMask("Ground"));
        return hit ? hit.distance : 99f;
    }

    // ---------------------------------------------------------------- LEVEL
    private class Level
    {
        private readonly List<Tilemap> maps;
        public readonly int MinX, MaxX, MinY, MaxY;
        public int Width { get { return MaxX - MinX + 1; } }
        public float Left { get { return maps[0].CellToWorld(new Vector3Int(MinX, 0, 0)).x; } }
        public float Right { get { return maps[0].CellToWorld(new Vector3Int(MaxX + 1, 0, 0)).x; } }
        public float Bottom { get { return maps[0].CellToWorld(new Vector3Int(0, MinY, 0)).y; } }
        public float Top { get { return maps[0].CellToWorld(new Vector3Int(0, MaxY + 1, 0)).y; } }

        public Level(List<Tilemap> tilemaps)
        {
            maps = tilemaps;
            foreach (Tilemap m in maps) m.CompressBounds();
            MinX = maps.Min(m => m.cellBounds.xMin);
            MaxX = maps.Max(m => m.cellBounds.xMax) - 1;
            MinY = maps.Min(m => m.cellBounds.yMin);
            MaxY = maps.Max(m => m.cellBounds.yMax) - 1;
        }

        private bool Solid(int x, int y) { return maps.Any(m => m.HasTile(new Vector3Int(x, y, 0))); }

        // Lowest tile in this column with two empty cells above it.
        public int? Surface(int x)
        {
            for (int y = MinY; y <= MaxY; y++)
                if (Solid(x, y) && !Solid(x, y + 1) && !Solid(x, y + 2)) return y;
            return null;
        }

        public bool Flat(int x, int radius)
        {
            int? y = Surface(x);
            if (!y.HasValue) return false;
            for (int i = -radius; i <= radius; i++) if (Surface(x + i) != y) return false;
            return true;
        }

        public float CenterX(int x)
        {
            return (maps[0].CellToWorld(new Vector3Int(x, 0, 0)).x + maps[0].CellToWorld(new Vector3Int(x + 1, 0, 0)).x) / 2f;
        }

        public int? ColumnOf(string spriteName)
        {
            foreach (Tilemap m in maps)
                foreach (Vector3Int cell in m.cellBounds.allPositionsWithin)
                {
                    Sprite s = m.GetSprite(cell);
                    if (s != null && s.name == spriteName) return cell.x;
                }
            return null;
        }

        // World position above the walking surface of a column.
        public Vector3 Above(int x, float height)
        {
            float top = maps[0].CellToWorld(new Vector3Int(x, Surface(x).Value + 1, 0)).y;
            return new Vector3(CenterX(x), top + height, 0f);
        }
    }

    private static List<Tilemap> FindGround(Scene scene)
    {
        List<Tilemap> picked = Selection.gameObjects.Select(g => g.GetComponent<Tilemap>())
            .Where(t => t != null && t.gameObject.scene == scene && t.GetUsedTilesCount() > 0).ToList();
        if (picked.Count > 0) return picked;

        List<Tilemap> all = All<Tilemap>(scene).Where(t => t.gameObject.activeInHierarchy && t.GetUsedTilesCount() > 0).ToList();
        List<Tilemap> solid = all.Where(t => !DecorWords.Any(w => t.name.ToLowerInvariant().Contains(w))).ToList();
        return solid.Count > 0 ? solid : all;
    }

    private static void SetupGround(List<Tilemap> ground, int layer)
    {
        foreach (Tilemap map in ground)
        {
            GameObject go = map.gameObject;
            go.layer = layer;
            var ownTiles = go.GetComponent<TilemapCollider2D>();
            var ownComposite = go.GetComponent<CompositeCollider2D>();
            if (ownTiles != null && ownComposite != null)
            {
                // Merge the tiles, so characters do not trip over the seams between them.
                ownComposite.geometryType = CompositeCollider2D.GeometryType.Polygons;
                ownTiles.compositeOperation = Collider2D.CompositeOperation.Merge;
            }
            if (go.GetComponent<Collider2D>() != null) continue; // Keep your own collider setup.

            var tileCollider = go.AddComponent<TilemapCollider2D>();
            var body = go.GetComponent<Rigidbody2D>();
            if (body == null) body = go.AddComponent<Rigidbody2D>();
            body.bodyType = RigidbodyType2D.Static;
            var composite = go.AddComponent<CompositeCollider2D>();
            composite.geometryType = CompositeCollider2D.GeometryType.Polygons;
            tileCollider.compositeOperation = Collider2D.CompositeOperation.Merge;
        }
    }

    // ---------------------------------------------------------------- PREFABS
    private static void MakePrefabs(int groundLayer, int enemyLayer)
    {
        MakePrefab("Player", go =>
        {
            go.AddComponent<SpriteRenderer>().sprite = Spr("tilemap-characters_packed_0");
            var box = go.AddComponent<BoxCollider2D>();
            box.size = new Vector2(0.75f, 1.2f);
            box.offset = new Vector2(0f, -0.067f);
            go.AddComponent<PlayerController>(); // Also adds the Rigidbody2D.
            CompletePlayer(go, groundLayer);
        });

        MakePrefab("Erlik", go =>
        {
            go.tag = "Enemy";
            go.layer = enemyLayer;
            go.AddComponent<SpriteRenderer>().sprite = Spr("tilemap-characters_packed_18");
            var box = go.AddComponent<BoxCollider2D>();
            box.size = new Vector2(0.75f, 0.65f);
            box.offset = new Vector2(0f, -0.342f);
            var erlik = go.AddComponent<Erlik>();
            Body(go, 3f);
            go.AddComponent<Animator>().runtimeAnimatorController = ErlikAnimator();
            Set(erlik, "obstacleLayers", (1 << groundLayer) | (1 << enemyLayer));
            Set(erlik, "turnAtLedges", true);
        });

        MakePrefab("Coin", go =>
        {
            go.AddComponent<SpriteRenderer>().sprite = Spr("tilemap_packed_151");
            var circle = go.AddComponent<CircleCollider2D>();
            circle.radius = 0.35f;
            circle.isTrigger = true;
            Set(go.AddComponent<Coin>(), "pickupSound", Load<AudioClip>(Dir + "Audio/coin.wav"));
        });

        MakePrefab("Goal", go =>
        {
            go.AddComponent<BoxCollider2D>().isTrigger = true;
            go.AddComponent<Goal>();
        });

        MakePrefab("KillZone", go =>
        {
            go.AddComponent<BoxCollider2D>().isTrigger = true;
            go.AddComponent<KillZone>();
        });
    }

    private static void MakePrefab(string name, Action<GameObject> build)
    {
        string path = Pre + name + ".prefab";
        if (AssetDatabase.LoadAssetAtPath<GameObject>(path) != null) return; // Keep your edits.
        var go = new GameObject(name);
        try { build(go); PrefabUtility.SaveAsPrefabAsset(go, path); }
        finally { Object.DestroyImmediate(go); }
    }

    // Everything PlayerController.cs needs in order to work.
    private static void CompletePlayer(GameObject go, int groundLayer)
    {
        go.tag = "Player";
        if (go.GetComponent<SpriteRenderer>() == null) go.AddComponent<SpriteRenderer>().sprite = Spr("tilemap-characters_packed_0");
        if (go.GetComponent<Collider2D>() == null) go.AddComponent<BoxCollider2D>();
        Body(go, 2.2f); // Jump of about 4.5 tiles: clears the 4-tile pipes.

        // Without friction the player does not stick to walls.
        Collider2D col = go.GetComponent<Collider2D>();
        if (col.sharedMaterial == null) col.sharedMaterial = NoFriction();

        var anim = go.GetComponent<Animator>();
        if (anim == null) anim = go.AddComponent<Animator>();
        if (anim.runtimeAnimatorController == null) anim.runtimeAnimatorController = PlayerAnimator();

        var pc = go.GetComponent<PlayerController>();
        var so = new SerializedObject(pc);
        if (so.FindProperty("groundCheck").objectReferenceValue == null)
        {
            Transform check = new GameObject("GroundCheck").transform;
            check.SetParent(go.transform, false);
            float feet = -0.5f;
            var box = col as BoxCollider2D;
            if (box != null) feet = box.offset.y - box.size.y / 2f;
            check.localPosition = new Vector3(0f, feet, 0f);
            Set(pc, "groundCheck", check);
        }
        if (so.FindProperty("groundLayer").intValue == 0) Set(pc, "groundLayer", 1 << groundLayer);
    }

    private static PhysicsMaterial2D NoFriction()
    {
        string path = Pre + "NoFriction.physicsMaterial2D";
        var mat = AssetDatabase.LoadAssetAtPath<PhysicsMaterial2D>(path);
        if (mat != null) return mat;
        mat = new PhysicsMaterial2D("NoFriction") { friction = 0f, bounciness = 0f };
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    private static void Body(GameObject go, float gravity)
    {
        var rb = go.GetComponent<Rigidbody2D>();
        if (rb == null) rb = go.AddComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Dynamic;
        rb.gravityScale = gravity;
        rb.freezeRotation = true;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
    }

    private static GameObject Place(string prefab, Transform parent, Vector3 position, TilemapRenderer front)
    {
        var go = PrefabUtility.InstantiatePrefab(Load<GameObject>(Pre + prefab + ".prefab"), parent) as GameObject;
        go.transform.position = position;
        var sr = go.GetComponent<SpriteRenderer>();
        bool hasLayer = SortingLayer.layers.Any(l => l.name == CharLayer);
        sr.sortingLayerID = hasLayer ? SortingLayer.NameToID(CharLayer) : front.sortingLayerID;
        sr.sortingOrder = (hasLayer ? 0 : front.sortingOrder) + (prefab == "Player" ? 6 : 5);
        return go;
    }

    // ---------------------------------------------------------------- ANIMATION
    private static RuntimeAnimatorController PlayerAnimator()
    {
        string path = Ani + "Player.controller";
        var done = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (done != null) return done;

        var c = AnimatorController.CreateAnimatorControllerAtPath(path);
        c.AddParameter("Speed", AnimatorControllerParameterType.Float);
        c.AddParameter("IsGrounded", AnimatorControllerParameterType.Bool);
        AnimatorStateMachine sm = c.layers[0].stateMachine;
        AnimatorState idle = State(sm, "Idle", Clip("Player_Idle", 2f, "tilemap-characters_packed_0"));
        AnimatorState walk = State(sm, "Walk", Clip("Player_Walk", 8f, "tilemap-characters_packed_0", "tilemap-characters_packed_1"));
        AnimatorState jump = State(sm, "Jump", Clip("Player_Jump", 2f, "tilemap-characters_packed_1"));
        sm.defaultState = idle;

        Link(idle, walk).AddCondition(AnimatorConditionMode.Greater, 0.1f, "Speed");
        Link(walk, idle).AddCondition(AnimatorConditionMode.Less, 0.1f, "Speed");
        Link(idle, jump).AddCondition(AnimatorConditionMode.IfNot, 0f, "IsGrounded");
        Link(walk, jump).AddCondition(AnimatorConditionMode.IfNot, 0f, "IsGrounded");
        Link(jump, idle).AddCondition(AnimatorConditionMode.If, 0f, "IsGrounded");
        return c;
    }

    private static RuntimeAnimatorController ErlikAnimator()
    {
        string path = Ani + "Erlik.controller";
        var done = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (done != null) return done;
        var c = AnimatorController.CreateAnimatorControllerAtPath(path);
        State(c.layers[0].stateMachine, "Walk", Clip("Erlik_Walk", 5f, "tilemap-characters_packed_18", "tilemap-characters_packed_19"));
        return c;
    }

    private static AnimatorState State(AnimatorStateMachine sm, string name, AnimationClip clip)
    {
        AnimatorState s = sm.AddState(name);
        s.motion = clip;
        return s;
    }

    private static AnimatorStateTransition Link(AnimatorState from, AnimatorState to)
    {
        AnimatorStateTransition t = from.AddTransition(to);
        t.hasExitTime = false;
        t.duration = 0f;
        return t;
    }

    private static AnimationClip Clip(string name, float fps, params string[] sprites)
    {
        var clip = new AnimationClip { frameRate = fps };
        // The first sprite is repeated at the end so every frame lasts equally long.
        ObjectReferenceKeyframe[] keys = sprites.Concat(new[] { sprites[0] })
            .Select((s, i) => new ObjectReferenceKeyframe { time = i / fps, value = Spr(s) }).ToArray();
        AnimationUtility.SetObjectReferenceCurve(clip,
            EditorCurveBinding.PPtrCurve("", typeof(SpriteRenderer), "m_Sprite"), keys);
        AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);
        AssetDatabase.CreateAsset(clip, Ani + name + ".anim");
        return clip;
    }

    // ---------------------------------------------------------------- CAMERA AND UI
    private static void SetupCamera(Scene scene, Transform target, Level level)
    {
        List<Camera> cams = All<Camera>(scene).ToList();
        Camera cam = cams.FirstOrDefault(c => c.CompareTag("MainCamera")) ?? cams.FirstOrDefault();
        if (cam == null) cam = new GameObject("Main Camera", typeof(Camera), typeof(AudioListener)).GetComponent<Camera>();
        cam.gameObject.tag = "MainCamera";
        if (!cam.orthographic) { cam.orthographic = true; cam.orthographicSize = 6f; }

        var follow = cam.GetComponent<CameraFollow>();
        if (follow == null) follow = cam.gameObject.AddComponent<CameraFollow>();
        Set(follow, "target", target);
        Set(follow, "levelLeft", level.Left);
        Set(follow, "levelRight", level.Right);
        Set(follow, "levelBottom", level.Bottom);
        Set(follow, "levelTop", Mathf.Max(level.Top + 4f, level.Bottom + cam.orthographicSize * 2f));
        cam.transform.position = new Vector3(target.position.x, target.position.y + 1f, -10f);
    }

    private static void MakeUI(Transform root, GameManager gm)
    {
        var canvasGo = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasGo.transform.SetParent(root);
        var canvas = canvasGo.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;
        var scaler = canvasGo.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        Vector2 topLeft = new Vector2(0f, 1f), topRight = new Vector2(1f, 1f);
        Icon(canvasGo.transform, "LivesIcon", "tilemap_packed_44", new Vector2(40f, -30f));
        TMP_Text lives = Label(canvasGo.transform, "LivesText", "x 3", 56f, topLeft, new Vector2(125f, -30f), TextAlignmentOptions.Left);
        Icon(canvasGo.transform, "CoinsIcon", "tilemap_packed_151", new Vector2(300f, -30f));
        TMP_Text coins = Label(canvasGo.transform, "CoinsText", "x 0", 56f, topLeft, new Vector2(385f, -30f), TextAlignmentOptions.Left);
        TMP_Text time = Label(canvasGo.transform, "TimeText", "TIME 120", 56f, topRight, new Vector2(-40f, -30f), TextAlignmentOptions.Right);

        var hud = canvasGo.AddComponent<HUD>();
        Set(hud, "coinsText", coins);
        Set(hud, "livesText", lives);
        Set(hud, "timeText", time);

        SetIfEmpty(gm, "winPanel", Panel(canvasGo.transform, "WinPanel", "YOU WIN!", new Color(0.07f, 0.3f, 0.25f, 0.88f), gm));
        SetIfEmpty(gm, "losePanel", Panel(canvasGo.transform, "LosePanel", "GAME OVER", new Color(0.3f, 0.06f, 0.1f, 0.88f), gm));
    }

    private static GameObject Panel(Transform parent, string name, string title, Color color, GameManager gm)
    {
        var panel = new GameObject(name, typeof(RectTransform), typeof(Image));
        panel.transform.SetParent(parent, false);
        var rt = (RectTransform)panel.transform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        panel.GetComponent<Image>().color = color;

        Vector2 mid = new Vector2(0.5f, 0.5f);
        TMP_Text t = Label(panel.transform, "Title", title, 130f, mid, new Vector2(0f, 110f), TextAlignmentOptions.Center);
        t.rectTransform.sizeDelta = new Vector2(1400f, 180f);

        var button = new GameObject("PlayAgainButton", typeof(RectTransform), typeof(Image), typeof(Button));
        button.transform.SetParent(panel.transform, false);
        var brt = (RectTransform)button.transform;
        brt.sizeDelta = new Vector2(420f, 110f);
        brt.anchoredPosition = new Vector2(0f, -90f);
        button.GetComponent<Image>().color = new Color(1f, 0.8f, 0.27f);
        TMP_Text bt = Label(button.transform, "Text", "Play again", 56f, mid, Vector2.zero, TextAlignmentOptions.Center);
        bt.color = new Color(0.15f, 0.12f, 0.21f);
        UnityEventTools.AddPersistentListener(button.GetComponent<Button>().onClick, gm.Restart);

        panel.SetActive(false);
        return panel;
    }

    private static TMP_Text Label(Transform parent, string name, string text, float size, Vector2 anchor, Vector2 pos, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        t.text = text; t.fontSize = size; t.alignment = align; t.color = Color.white; t.raycastTarget = false;
        RectTransform rt = t.rectTransform;
        rt.anchorMin = rt.anchorMax = rt.pivot = anchor;
        rt.sizeDelta = new Vector2(400f, 72f);
        rt.anchoredPosition = pos;
        return t;
    }

    private static void Icon(Transform parent, string name, string sprite, Vector2 pos)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.sprite = Spr(sprite); img.raycastTarget = false;
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = new Vector2(72f, 72f);
        rt.anchoredPosition = pos;
    }

    // ---------------------------------------------------------------- HELPERS
    private static void ImportSprites()
    {
        // Characters use the same pixel size as the tiles (18 px = 1 unit) and stay sharp.
        var ti = AssetImporter.GetAtPath(Chars) as TextureImporter;
        if (ti == null) throw new FileNotFoundException("Dosya eksik: " + Chars);
        if (Mathf.Approximately(ti.spritePixelsPerUnit, 18f) && ti.filterMode == FilterMode.Point) return;
        ti.spritePixelsPerUnit = 18f;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.SaveAndReimport();
    }

    // PlayerController.cs reads the project-wide input actions.
    private static void FixInputActions()
    {
        if (InputSystem.actions != null && InputSystem.actions.FindAction("Player/Jump") != null) return;
        foreach (string guid in AssetDatabase.FindAssets("t:InputActionAsset", new[] { "Assets" }))
        {
            var asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(AssetDatabase.GUIDToAssetPath(guid));
            if (asset == null || asset.FindAction("Player/Move") == null || asset.FindAction("Player/Jump") == null) continue;
            InputSystem.actions = asset;
            return;
        }
        Info("Player/Move ve Player/Jump input action'ları bulunamadı.\nEdit > Project Settings > Input System Package > " +
             "'Create a new project-wide Action Asset' butonuna bas. Kurulum devam ediyor.");
    }

    private static void AddTag(string tag)
    {
        if (UnityEditorInternal.InternalEditorUtility.tags.Contains(tag)) return;
        var so = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        SerializedProperty tags = so.FindProperty("tags");
        int i = tags.arraySize;
        tags.InsertArrayElementAtIndex(i);
        tags.GetArrayElementAtIndex(i).stringValue = tag;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static int AddLayer(string name)
    {
        int found = LayerMask.NameToLayer(name);
        if (found >= 0) return found;
        var so = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        SerializedProperty layers = so.FindProperty("layers");
        for (int i = 6; i < layers.arraySize; i++)
        {
            SerializedProperty p = layers.GetArrayElementAtIndex(i);
            if (!string.IsNullOrEmpty(p.stringValue)) continue;
            p.stringValue = name;
            so.ApplyModifiedPropertiesWithoutUndo();
            return i;
        }
        return -1;
    }

    // Writes a private [SerializeField] the same way the Inspector does.
    private static void Set(Object target, string field, object value)
    {
        var so = new SerializedObject(target);
        SerializedProperty p = so.FindProperty(field);
        if (p == null) { Debug.LogWarning(target.GetType().Name + "." + field + " not found"); return; }
        if (value is Object) p.objectReferenceValue = (Object)value;
        else if (value is bool) p.boolValue = (bool)value;
        else if (value is float) p.floatValue = (float)value;
        else if (value is int) p.intValue = (int)value;
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void SetIfEmpty(Object target, string field, Object value)
    {
        SerializedProperty p = new SerializedObject(target).FindProperty(field);
        if (p != null && p.objectReferenceValue == null) Set(target, field, value);
    }

    private static IEnumerable<T> All<T>(Scene scene) where T : Component
    {
        return scene.GetRootGameObjects().SelectMany(g => g.GetComponentsInChildren<T>(true));
    }

    private static T Load<T>(string path) where T : Object
    {
        T asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null) throw new FileNotFoundException("Dosya eksik: " + path);
        return asset;
    }

    private static Sprite Spr(string name)
    {
        string path = name.StartsWith("tilemap-characters") ? Chars : Tiles;
        Sprite s = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Sprite>().FirstOrDefault(x => x.name == name);
        if (s == null) throw new FileNotFoundException("Sprite eksik: " + name);
        return s;
    }

    private static Transform Group(string name, Transform parent)
    {
        Transform t = new GameObject(name).transform;
        t.SetParent(parent);
        return t;
    }

    private static void Folder(string name)
    {
        if (!AssetDatabase.IsValidFolder(Dir + name)) AssetDatabase.CreateFolder(Dir.TrimEnd('/'), name);
    }

    private static void Info(string message)
    {
        Debug.Log("[DOT2015] " + message);
        File.AppendAllText("Logs/dot2015.txt", DateTime.Now.ToString("HH:mm:ss") + " " + message.Replace("\n", " ") + "\n");
    }
}
