using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace Snow;

public sealed class SnowPlugin : BasePlugin
{
    public override string ModuleName => "Snow";
    public override string ModuleVersion => "2.2.0";
    public override string ModuleAuthor => "RezTop";
    public override string ModuleDescription => "Christmas decorations, snowfall and admin editor";

    private SnowConfig _config = new();
    private readonly Dictionary<int, CParticleSystem> _playerSnow = new();
    private readonly List<DecorationInstance> _decorations = new();
    private readonly Dictionary<int, int> _selectedBySlot = new();
    private readonly Dictionary<int, float> _moveStepBySlot = new();
    private readonly Dictionary<int, float> _rotateStepBySlot = new();
    private readonly Dictionary<int, SnowMenuState> _menuStates = new();
    private readonly Dictionary<int, float> _menuLastInput = new();
    private readonly Dictionary<int, float> _savedPlayerSpeed = new();
    private readonly HashSet<int> _frozenPlayerSlots = new();
    private readonly Dictionary<int, Dictionary<int, DateTime>> _insideDecorationSince = new();
    private readonly List<TeleportPointData> _teleportPoints = new();
    private const double DecorationEjectDelaySeconds = 8.0;
    private const float DecorationPlayerPadding = 18f;
    private const float MinimumTeleportPointDistance = 300f;
    private static readonly Dictionary<string, PlayerButtons> MenuButtons = new(StringComparer.OrdinalIgnoreCase)
    {
        ["W"] = PlayerButtons.Forward, ["S"] = PlayerButtons.Back,
        ["E"] = PlayerButtons.Use, ["A"] = PlayerButtons.Moveleft,
        ["R"] = PlayerButtons.Reload
    };

    private string ConfigPath => Path.Combine(ModuleDirectory, "config.json");
    private string GetMapDataPath(string mapName) => Path.Combine(ModuleDirectory, "map_data", $"{mapName}.json");
    private string GetMapTeleportPointsPath(string mapName) => Path.Combine(ModuleDirectory, "map_data", $"{mapName}_snowpoints.json");
    private string MapDataPath => GetMapDataPath(Server.MapName);
    private int _mapLoadGeneration;

    public override void Load(bool hotReload)
    {
        LoadConfig();
        RegisterListener<Listeners.OnServerPrecacheResources>(OnServerPrecacheResources);
        RegisterListener<Listeners.OnMapStart>(OnMapStart);
        RegisterListener<Listeners.OnTick>(OnMenuTick);
        RegisterListener<Listeners.CheckTransmit>(OnCheckTransmit);
        RegisterListener<Listeners.OnMapEnd>(OnMapEnd);
        RegisterEventHandler<EventRoundStart>(OnRoundStart);
        RegisterEventHandler<EventPlayerSpawn>(OnPlayerSpawn);
        RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath);
        RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect, HookMode.Pre);
        if (hotReload)
        {
            LoadMapTeleportPoints(Server.MapName);
            ScheduleMapDecorationLoad(Server.MapName);
        }
    }

    public override void OnAllPluginsLoaded(bool hotReload)
    {

    }

    public override void Unload(bool hotReload)
    {
        foreach (var player in Utilities.GetPlayers())
            if (player != null && player.IsValid) SetMenuFrozen(player, false);
        RemoveAllSnow();
        RemoveAllDecorations();
        RemoveListener<Listeners.OnServerPrecacheResources>(OnServerPrecacheResources);
        RemoveListener<Listeners.OnMapStart>(OnMapStart);
        RemoveListener<Listeners.OnTick>(OnMenuTick);
        RemoveListener<Listeners.CheckTransmit>(OnCheckTransmit);
        RemoveListener<Listeners.OnMapEnd>(OnMapEnd);
        DeregisterEventHandler<EventRoundStart>(OnRoundStart);
        DeregisterEventHandler<EventPlayerSpawn>(OnPlayerSpawn);
        DeregisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        DeregisterEventHandler<EventPlayerDeath>(OnPlayerDeath);
        DeregisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect, HookMode.Pre);
    }

    private void LoadConfig()
    {
        try
        {
            Directory.CreateDirectory(ModuleDirectory);
            if (!File.Exists(ConfigPath))
                File.WriteAllText(ConfigPath, JsonSerializer.Serialize(new SnowConfig(), JsonOptions()));
            _config = JsonSerializer.Deserialize<SnowConfig>(File.ReadAllText(ConfigPath), JsonOptions()) ?? new SnowConfig();
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load Snow config; using defaults.");
            _config = new SnowConfig();
        }
    }

    private static JsonSerializerOptions JsonOptions() => new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private bool IsAdmin(CCSPlayerController? player)
    {
        if (player == null || !player.IsValid)
            return false;
        if (AdminManager.PlayerHasPermissions(player, "@css/root"))
            return true;
        player.PrintToChat("[Snow] Нет доступа. Редактор доступен только администраторам.");
        return false;
    }

    private void OnServerPrecacheResources(ResourceManifest manifest)
    {
        AddResourceIfSet(manifest, _config.SnowParticle);
        AddResourceIfSet(manifest, _config.TreeModel);
        AddResourceIfSet(manifest, _config.GarlandModel);
        AddResourceIfSet(manifest, _config.GiftModel);
        AddResourceIfSet(manifest, _config.SnowmanModel);
    }

    private void AddResourceIfSet(ResourceManifest manifest, string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        manifest.AddResource(path);
        Logger.LogInformation("Added Snow resource to map manifest: {ResourcePath}", path);
    }

    private void OnMapStart(string mapName)
    {
        // Registering resources in the manifest is required for clients; explicitly
        // precache models on the server as well before any prop_dynamic is spawned.
        PrecacheModelIfSet("tree", _config.TreeModel);
        PrecacheModelIfSet("garland", _config.GarlandModel);
        PrecacheModelIfSet("gift", _config.GiftModel);
        PrecacheModelIfSet("snowman", _config.SnowmanModel);

        LoadMapTeleportPoints(mapName);
        ScheduleMapDecorationLoad(mapName);
    }

    // Wait several server frames so the new map and its entity system are ready.
    // The map name is captured from OnMapStart instead of reading Server.MapName later.
    private void ScheduleMapDecorationLoad(string mapName)
    {
        var generation = ++_mapLoadGeneration;

        void WaitForMapReady(int framesRemaining)
        {
            Server.NextFrame(() =>
            {
                if (generation != _mapLoadGeneration)
                    return;

                if (framesRemaining > 1)
                {
                    WaitForMapReady(framesRemaining - 1);
                    return;
                }

                LoadMapDecorations(mapName);
            });
        }

        WaitForMapReady(3);
    }

    private void PrecacheModelIfSet(string kind, string modelPath)
    {
        if (string.IsNullOrWhiteSpace(modelPath))
            return;

        try
        {
            Server.PrecacheModel(modelPath);
            Logger.LogInformation("Precached Snow {Kind} model: {ModelPath}", kind, modelPath);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to precache Snow {Kind} model: {ModelPath}", kind, modelPath);
        }
    }

    private void OnMapEnd()
    {
        // Invalidate any pending load callback from the map that is ending.
        _mapLoadGeneration++;
        foreach (var player in Utilities.GetPlayers())
            if (player != null && player.IsValid) SetMenuFrozen(player, false);
        RemoveAllSnow();
        RemoveAllDecorations();
        _teleportPoints.Clear();
        _selectedBySlot.Clear();
        _menuStates.Clear();
    }

    private HookResult OnRoundStart(EventRoundStart ev, GameEventInfo info)
    {
        var mapName = Server.MapName;
        Logger.LogInformation("Round started on {MapName}; scheduling Snow decoration check in 2 seconds.", mapName);
        AddTimer(2.0f, () =>
        {
            if (!string.Equals(Server.MapName, mapName, StringComparison.OrdinalIgnoreCase))
                return;

            // Keep existing entities when they survived the round transition.
            // If the game removed any of them (or the list is empty), rebuild from this map's JSON.
            if (_decorations.Count > 0 && _decorations.All(x => x.Entity != null && x.Entity.IsValid))
            {
                Logger.LogInformation("Snow decorations are still valid after round start; no restore needed.");
                return;
            }

            Logger.LogInformation("Restoring Snow decorations 2 seconds after round start on {MapName}.", mapName);
            LoadMapDecorations(mapName);
        });
        return HookResult.Continue;
    }

    private HookResult OnPlayerConnectFull(EventPlayerConnectFull ev, GameEventInfo info)
    {
        var player = ev.Userid;
        if (player != null && player.IsValid)
            Server.NextFrame(() => ApplySnow(player));
        return HookResult.Continue;
    }

    private HookResult OnPlayerSpawn(EventPlayerSpawn ev, GameEventInfo info)
    {
        var player = ev.Userid;
        if (player != null) _insideDecorationSince.Remove(player.Slot);
        if (player == null || !player.IsValid)
            return HookResult.Continue;
        Server.NextFrame(() => ApplySnow(player));
        return HookResult.Continue;
    }

    private HookResult OnPlayerDeath(EventPlayerDeath ev, GameEventInfo info)
    {
        if (ev.Userid != null)
        {
            RemoveSnow(ev.Userid.Slot);
            _insideDecorationSince.Remove(ev.Userid.Slot);
        }
        return HookResult.Continue;
    }
    private HookResult OnPlayerDisconnect(EventPlayerDisconnect ev, GameEventInfo info)
    {
        if (ev.Userid != null)
        {
            RemoveSnow(ev.Userid.Slot);
            _selectedBySlot.Remove(ev.Userid.Slot);
            _moveStepBySlot.Remove(ev.Userid.Slot);
            _rotateStepBySlot.Remove(ev.Userid.Slot);
            _menuStates.Remove(ev.Userid.Slot);
            _menuLastInput.Remove(ev.Userid.Slot);
            SetMenuFrozen(ev.Userid, false);
            _savedPlayerSpeed.Remove(ev.Userid.Slot);
            _frozenPlayerSlots.Remove(ev.Userid.Slot);
            _insideDecorationSince.Remove(ev.Userid.Slot);
        }
        return HookResult.Continue;
    }

    // Hide only the decorations that contain the current viewer. The entity remains
    // transmitted normally to every other player.
    private void OnCheckTransmit(CCheckTransmitInfoList infoList)
    {
        if (_decorations.Count == 0)
            return;

        foreach (var (info, viewer) in infoList)
        {
            if (viewer == null || !viewer.IsValid || !TryGetPawn(viewer, out var pawn))
                continue;
            if (pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
                continue;

            var origin = pawn.AbsOrigin;
            if (origin == null)
                continue;

            var playerCenter = new Vector(origin.X, origin.Y, origin.Z + 36f);
            foreach (var decoration in _decorations)
            {
                if (decoration.Entity == null || !decoration.Entity.IsValid)
                    continue;

                if (IsInsideDecoration(playerCenter, decoration, 0f))
                    info.TransmitEntities.Remove(decoration.Entity);
            }
        }
    }

    // Track continuous time inside each decoration. Leaving it resets that decoration's timer.
    private void UpdateDecorationOccupancy(CCSPlayerController player)
    {
        if (_decorations.Count == 0 || !TryGetPawn(player, out var pawn) ||
            pawn.LifeState != (byte)LifeState_t.LIFE_ALIVE)
        {
            _insideDecorationSince.Remove(player.Slot);
            return;
        }

        var origin = pawn.AbsOrigin;
        if (origin == null)
        {
            _insideDecorationSince.Remove(player.Slot);
            return;
        }

        var playerCenter = new Vector(origin.X, origin.Y, origin.Z + 36f);
        if (!_insideDecorationSince.TryGetValue(player.Slot, out var timers))
            _insideDecorationSince[player.Slot] = timers = new Dictionary<int, DateTime>();

        var now = DateTime.UtcNow;
        var currentlyInside = new HashSet<int>();

        for (var i = 0; i < _decorations.Count; i++)
        {
            var decoration = _decorations[i];
            if (decoration.Entity == null || !decoration.Entity.IsValid ||
                !IsInsideDecoration(playerCenter, decoration, DecorationPlayerPadding))
                continue;

            currentlyInside.Add(i);
            if (!timers.TryGetValue(i, out var enteredAt))
            {
                timers[i] = now;
                continue;
            }

            if ((now - enteredAt).TotalSeconds >= DecorationEjectDelaySeconds &&
                TeleportPlayerToRandomPoint(player, pawn))
            {
                _insideDecorationSince.Remove(player.Slot);
                return;
            }
        }

        foreach (var index in timers.Keys.Where(index => !currentlyInside.Contains(index)).ToArray())
            timers.Remove(index);

        if (timers.Count == 0)
            _insideDecorationSince.Remove(player.Slot);
    }

    private bool IsInsideDecoration(Vector point, DecorationInstance decoration, float padding)
    {
        if (!TryGetDecorationBounds(decoration, out var minX, out var minY, out var minZ,
            out var maxX, out var maxY, out var maxZ))
            return false;

        return point.X >= minX - padding && point.X <= maxX + padding &&
               point.Y >= minY - padding && point.Y <= maxY + padding &&
               point.Z >= minZ - padding && point.Z <= maxZ + padding;
    }

    // Convert the model's local collision box into a world-space, yaw-rotated AABB.
    private static bool TryGetDecorationBounds(DecorationInstance decoration,
        out float minX, out float minY, out float minZ,
        out float maxX, out float maxY, out float maxZ)
    {
        minX = minY = minZ = maxX = maxY = maxZ = 0f;
        var entity = decoration.Entity;
        if (entity == null || !entity.IsValid || entity.Collision == null)
            return false;

        var localMins = entity.Collision.Mins;
        var localMaxs = entity.Collision.Maxs;
        var radians = decoration.Yaw * MathF.PI / 180f;
        var cos = MathF.Cos(radians);
        var sin = MathF.Sin(radians);
        var first = true;

        foreach (var x in new[] { localMins.X, localMaxs.X })
        foreach (var y in new[] { localMins.Y, localMaxs.Y })
        {
            var worldX = decoration.X + x * cos - y * sin;
            var worldY = decoration.Y + x * sin + y * cos;
            if (first)
            {
                minX = maxX = worldX;
                minY = maxY = worldY;
                first = false;
            }
            else
            {
                minX = MathF.Min(minX, worldX);
                maxX = MathF.Max(maxX, worldX);
                minY = MathF.Min(minY, worldY);
                maxY = MathF.Max(maxY, worldY);
            }
        }

        minZ = decoration.Z + localMins.Z;
        maxZ = decoration.Z + localMaxs.Z;
        return maxX > minX && maxY > minY && maxZ > minZ;
    }

    private bool TeleportPlayerToRandomPoint(CCSPlayerController player, CCSPlayerPawn pawn)
    {
        var origin = pawn.AbsOrigin;
        if (origin == null || _teleportPoints.Count == 0)
            return false;

        var minimumDistanceSquared = MinimumTeleportPointDistance * MinimumTeleportPointDistance;
        var candidates = _teleportPoints.Where(point =>
        {
            var dx = point.X - origin.X;
            var dy = point.Y - origin.Y;
            var dz = point.Z - origin.Z;
            var distanceSquared = dx * dx + dy * dy + dz * dz;
            if (distanceSquared < minimumDistanceSquared)
                return false;

            var pointCenter = new Vector(point.X, point.Y, point.Z + 36f);
            return !_decorations.Any(other => IsInsideDecoration(pointCenter, other, 8f));
        }).ToList();

        if (candidates.Count == 0)
            return false;

        var selected = candidates[Random.Shared.Next(candidates.Count)];
        var target = new Vector(selected.X, selected.Y, selected.Z);
        var angles = new QAngle(selected.Pitch, selected.Yaw, selected.Roll);
        pawn.Teleport(target, angles, new Vector(0f, 0f, 0f));
        player.PrintToChat("[{RED}Snow{WHITE}] {GREEN}Вы были перемещены из новогодней декорации.");
        Logger.LogInformation("Teleported player {PlayerName} to random Snow point ({X}, {Y}, {Z}); {CandidateCount} valid points were available.",
            player.PlayerName, selected.X, selected.Y, selected.Z, candidates.Count);
        return true;
    }

    [ConsoleCommand("css_snowpoint", "Save the current position as a Snow teleport point.")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void AddSnowTeleportPoint(CCSPlayerController? player, CommandInfo command)
    {
        if (!IsAdmin(player) || !TryGetPawn(player!, out var pawn))
            return;

        var origin = pawn.AbsOrigin;
        if (origin == null)
            return;

        var angles = pawn.EyeAngles;
        _teleportPoints.Add(new TeleportPointData
        {
            X = origin.X, Y = origin.Y, Z = origin.Z,
            Pitch = angles.X, Yaw = angles.Y, Roll = 0f
        });
        SaveMapTeleportPoints();
        player!.PrintToChat("[{RED}Snow{WHITE}] {GREEN}Точка телепортации сохранена. Всего точек на карте: " + _teleportPoints.Count + ".");
        Logger.LogInformation("Admin {PlayerName} added Snow teleport point #{PointCount} on map {MapName}.",
            player.PlayerName, _teleportPoints.Count, Server.MapName);
    }

    private void LoadMapTeleportPoints(string mapName)
    {
        _teleportPoints.Clear();
        var path = GetMapTeleportPointsPath(mapName);
        if (!File.Exists(path))
        {
            Logger.LogInformation("No Snow teleport points saved for map {MapName}.", mapName);
            return;
        }

        try
        {
            var points = JsonSerializer.Deserialize<List<TeleportPointData>>(File.ReadAllText(path), JsonOptions());
            if (points != null)
                _teleportPoints.AddRange(points);
            Logger.LogInformation("Loaded {PointCount} Snow teleport points for map {MapName}.", _teleportPoints.Count, mapName);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load Snow teleport points for map {MapName} from {Path}.", mapName, path);
        }
    }

    private void SaveMapTeleportPoints()
    {
        try
        {
            var path = GetMapTeleportPointsPath(Server.MapName);
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            File.WriteAllText(path, JsonSerializer.Serialize(_teleportPoints, JsonOptions()));
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to save Snow teleport points for map {MapName}.", Server.MapName);
        }
    }

    private void ApplySnow(CCSPlayerController player)
    {
        if (!_config.SnowEnabled || string.IsNullOrWhiteSpace(_config.SnowParticle) || !player.IsValid)
            return;

        RemoveSnow(player.Slot);
        var pawnHandle = player.PlayerPawn;
        if (pawnHandle == null || !pawnHandle.IsValid)
            return;
        var pawn = pawnHandle.Value;
        if (pawn == null || !pawn.IsValid)
            return;
        var origin = pawn.AbsOrigin;
        if (origin == null)
            return;

        var particle = Utilities.CreateEntityByName<CParticleSystem>("info_particle_system");
        if (particle == null)
            return;
        particle.StartActive = true;
        particle.EffectName = _config.SnowParticle;
        particle.DispatchSpawn();
        var position = new Vector(origin.X, origin.Y, origin.Z + _config.SnowHeight);
        particle.Teleport(position, pawn.EyeAngles);
        particle.AcceptInput("SetParent", pawn, null, "!activator");
        _playerSnow[player.Slot] = particle;
    }

    private void RemoveSnow(int slot)
    {
        if (!_playerSnow.Remove(slot, out var particle))
            return;
        if (particle != null && particle.IsValid)
            particle.Remove();
    }

    private void RemoveAllSnow()
    {
        foreach (var particle in _playerSnow.Values)
            if (particle != null && particle.IsValid)
                particle.Remove();
        _playerSnow.Clear();
    }

    [ConsoleCommand("css_snowadm", "Open the Snow admin decoration editor.")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void OpenAdminEditor(CCSPlayerController? player, CommandInfo command)
    {
        if (!IsAdmin(player)) return;
        _moveStepBySlot.TryAdd(player!.Slot, 5f);
        _rotateStepBySlot.TryAdd(player.Slot, 15f);
        _menuStates.Remove(player.Slot);
        OpenMainMenu(player);
    }

    private SnowMenu CreateMenu(string title) => new(title);

    private void OpenMenu(CCSPlayerController player, SnowMenu menu, bool pushHistory = true)
    {
        if (!player.IsValid) return;
        if (!_menuStates.TryGetValue(player.Slot, out var state))
            _menuStates[player.Slot] = state = new SnowMenuState();
        if (pushHistory && state.ActiveMenu != null)
            state.History.Push(state.ActiveMenu);
        state.ActiveMenu = menu;
        SetMenuFrozen(player, true);
        state.SelectedIndex = Math.Clamp(state.SelectedIndex, 0, Math.Max(0, menu.Options.Count - 1));
        state.PreviousButtons = player.Buttons.ToString();
        state.OpenedAt = DateTime.UtcNow;
        state.LastInput = DateTime.UtcNow;
        RenderMenu(player, state);
    }

    private void ReplaceMenu(CCSPlayerController player, SnowMenu menu)
        => OpenMenu(player, menu, false);

    private void OpenMainMenu(CCSPlayerController player)
    {
        if (!IsAdmin(player)) return;
        _menuStates.Remove(player.Slot);
        OpenMenu(player, CreateMenu("❄ Snow Editor")
            .Add("Создать объект", p => OpenModelMenu(p))
            .Add("Выбрать установленный объект", p => OpenDecorationList(p))
            .Add("Сохранить все объекты", p =>
            {
                SaveMapDecorations();
                p.PrintToChat("[Snow] Объекты сохранены для этой карты.");
                RenderCurrent(p);
            }));
    }

    private void OpenModelMenu(CCSPlayerController player)
    {
        if (!IsAdmin(player)) return;
        var menu = CreateMenu("Выбери модель");
        AddModelChoice(menu, "🎄 Ёлка", "tree", _config.TreeModel);
        AddModelChoice(menu, "💡 Гирлянда", "garland", _config.GarlandModel);
        AddModelChoice(menu, "🎁 Подарок", "gift", _config.GiftModel);
        AddModelChoice(menu, "⛄ Снеговик", "snowman", _config.SnowmanModel);
        OpenMenu(player, menu);
    }

    private void AddModelChoice(SnowMenu menu, string title, string kind, string model)
    {
        menu.Add(title, p =>
        {
            if (string.IsNullOrWhiteSpace(model))
            {
                p.PrintToChat("[Snow] Укажи путь модели в config.json и перезапусти карту.");
                RenderCurrent(p);
                return;
            }
            CreateDecoration(p, kind, model);
        });
    }

    private void CreateDecoration(CCSPlayerController player, string kind, string model)
    {
        if (!IsAdmin(player) || !TryGetPawn(player, out var pawn))
            return;
        var origin = pawn.AbsOrigin;
        if (origin == null)
            return;
        var yaw = pawn.EyeAngles.Y * MathF.PI / 180f;
        var position = new Vector(
            origin.X + MathF.Cos(yaw) * 100f,
            origin.Y + MathF.Sin(yaw) * 100f,
            origin.Z
        );
        var angles = new QAngle(0f, pawn.EyeAngles.Y, 0f);
        if (!SpawnDecoration(kind, model, position, angles))
        {
            player.PrintToChat("[Snow] Не удалось создать объект. Проверь путь модели и Workshop-аддон.");
            return;
        }
        var index = _decorations.Count - 1;
        SaveMapDecorations();
        _selectedBySlot[player.Slot] = index;
        player.PrintToChat("[Snow] Объект создан перед тобой. Настрой его положение и нажми «Сохранить».");
        OpenTransformMenu(player);
    }

    private void OpenDecorationList(CCSPlayerController player)
    {
        if (!IsAdmin(player)) return;
        var menu = CreateMenu("Объекты на этой карте");
        for (var i = 0; i < _decorations.Count; i++)
        {
            var index = i;
            var item = _decorations[index];
            menu.Add($"{GetKindName(item.Kind)} #{index + 1}", p =>
            {
                if (!IsAdmin(p)) return;
                _selectedBySlot[p.Slot] = index;
                OpenTransformMenu(p);
            });
        }
        if (_decorations.Count == 0)
            menu.Add("На карте пока нет объектов", _ => { });
        OpenMenu(player, menu);
    }

    private void OpenTransformMenu(CCSPlayerController player)
    {
        if (!IsAdmin(player)) return;
        if (!TryGetSelected(player, out var item, out var index))
        {
            OpenDecorationList(player);
            return;
        }
        var moveStep = _moveStepBySlot.TryGetValue(player.Slot, out var ms) && ms > 0 ? ms : 5f;
        var rotateStep = _rotateStepBySlot.TryGetValue(player.Slot, out var rs) && rs > 0 ? rs : 15f;
        var menu = CreateMenu($"{GetKindName(item.Kind)} #{index + 1}");
        menu.Add($"Позиция X:{item.X:0.0} Y:{item.Y:0.0} Z:{item.Z:0.0}", p =>
            p.PrintToChat($"[Snow] X={item.X:0.0} Y={item.Y:0.0} Z={item.Z:0.0} | Pitch={item.Pitch:0} Yaw={item.Yaw:0} Roll={item.Roll:0}"));
        menu.Add($"X − ({moveStep:0.##})", p => ChangeTransform(p, -moveStep, 0, 0, 0, 0, 0));
        menu.Add($"X + ({moveStep:0.##})", p => ChangeTransform(p, moveStep, 0, 0, 0, 0, 0));
        menu.Add($"Y − ({moveStep:0.##})", p => ChangeTransform(p, 0, -moveStep, 0, 0, 0, 0));
        menu.Add($"Y + ({moveStep:0.##})", p => ChangeTransform(p, 0, moveStep, 0, 0, 0, 0));
        menu.Add($"Z − ({moveStep:0.##})", p => ChangeTransform(p, 0, 0, -moveStep, 0, 0, 0));
        menu.Add($"Z + ({moveStep:0.##})", p => ChangeTransform(p, 0, 0, moveStep, 0, 0, 0));
        menu.Add($"Вращение X ({item.Pitch:0}°)", p => OpenRotationMenu(p, "X"));
        menu.Add($"Вращение Y ({item.Yaw:0}°)", p => OpenRotationMenu(p, "Y"));
        menu.Add($"Вращение Z ({item.Roll:0}°)", p => OpenRotationMenu(p, "Z"));
        menu.Add($"Шаг перемещения: {moveStep:0.##}", p => OpenStepMenu(p, false));
        menu.Add($"Шаг вращения: {rotateStep:0.##}°", p => OpenStepMenu(p, true));
        menu.Add("Сохранить объект", p =>
        {
            SaveMapDecorations();
            p.PrintToChat("[Snow] Положение объекта сохранено.");
            RenderCurrent(p);
        });
        menu.Add("Удалить объект", p => DeleteSelectedDecoration(p));
        OpenMenu(player, menu);
    }

    private void OpenRotationMenu(CCSPlayerController player, string axis)
    {
        if (!IsAdmin(player) || !TryGetSelected(player, out var item, out _)) return;
        var step = _rotateStepBySlot.TryGetValue(player.Slot, out var value) && value > 0 ? value : 15f;
        var current = axis == "X" ? item.Pitch : axis == "Y" ? item.Yaw : item.Roll;
        var menu = CreateMenu($"Вращение {axis} ({current:0}°)");
        menu.Add($"− {step:0.##}°", p => ChangeRotation(p, axis, -step));
        menu.Add($"+ {step:0.##}°", p => ChangeRotation(p, axis, step));
        OpenMenu(player, menu);
    }

    private void OpenStepMenu(CCSPlayerController player, bool rotation)
    {
        if (!IsAdmin(player)) return;
        var menu = CreateMenu(rotation ? "Шаг вращения" : "Шаг перемещения");
        foreach (var value in rotation ? new[] { 1f, 5f, 15f, 45f, 90f } : new[] { 0.5f, 1f, 5f, 10f, 25f, 50f })
        {
            var selected = value;
            menu.Add(rotation ? $"{selected:0.##}°" : $"{selected:0.##} units", p =>
            {
                if (rotation) _rotateStepBySlot[p.Slot] = selected;
                else _moveStepBySlot[p.Slot] = selected;
                GoBack(p);
                RenderCurrent(p);
            });
        }
        OpenMenu(player, menu);
    }

    private void OnMenuTick()
    {
        foreach (var player in Utilities.GetPlayers())
        {
            if (player == null || !player.IsValid) continue;

            UpdateDecorationOccupancy(player);

            if (_frozenPlayerSlots.Contains(player.Slot) &&
                player.PlayerPawn?.Value != null &&
                player.PlayerPawn.Value.IsValid)
            {
                player.PlayerPawn.Value.VelocityModifier = 0f;
            }

            if (!_menuStates.TryGetValue(player.Slot, out var state) || state.ActiveMenu == null)
                continue;

            // Center HTML is transient in CS2: refresh it every tick, just like AdminPlus.
            RenderMenu(player, state);

            var snapshot = player.Buttons.ToString();
            if (snapshot == state.PreviousButtons)
                continue;
            state.PreviousButtons = snapshot;

            // Ignore button transitions immediately after opening/replacing a menu.
            if (DateTime.UtcNow - state.OpenedAt < TimeSpan.FromMilliseconds(500) ||
                DateTime.UtcNow - state.LastInput < TimeSpan.FromMilliseconds(120))
                continue;

            if (HasMenuButton("R", player.Buttons))
            {
                CloseMenu(player);
                continue;
            }

            bool handled = false;
            if (HasMenuButton("W", player.Buttons))
            {
                MoveMenuSelection(state, -1);
                handled = true;
            }
            else if (HasMenuButton("S", player.Buttons))
            {
                MoveMenuSelection(state, 1);
                handled = true;
            }
            else if (HasMenuButton("A", player.Buttons))
            {
                GoBack(player);
                handled = true;
            }
            else if (HasMenuButton("E", player.Buttons))
            {
                var menu = state.ActiveMenu;
                if (menu != null && menu.Options.Count > 0)
                {
                    var option = menu.Options[Math.Clamp(state.SelectedIndex, 0, menu.Options.Count - 1)];
                    option.Action(player);
                }
                handled = true;
            }

            if (handled)
            {
                state.LastInput = DateTime.UtcNow;
                if (_menuStates.TryGetValue(player.Slot, out var current) && current.ActiveMenu != null)
                    RenderMenu(player, current);
            }
        }
    }

    private static bool HasMenuButton(string key, PlayerButtons buttons)
        => MenuButtons.TryGetValue(key, out var button) && buttons.HasFlag(button);

    private static void MoveMenuSelection(SnowMenuState state, int direction)
    {
        if (state.ActiveMenu == null || state.ActiveMenu.Options.Count == 0) return;
        state.SelectedIndex = (state.SelectedIndex + direction + state.ActiveMenu.Options.Count) % state.ActiveMenu.Options.Count;
    }

    private void GoBack(CCSPlayerController player)
    {
        if (!_menuStates.TryGetValue(player.Slot, out var state)) return;
        if (state.History.Count == 0)
        {
            CloseMenu(player);
            return;
        }
        state.ActiveMenu = state.History.Pop();
        state.SelectedIndex = Math.Clamp(state.SelectedIndex, 0, Math.Max(0, state.ActiveMenu.Options.Count - 1));
        state.OpenedAt = DateTime.UtcNow;
        state.PreviousButtons = player.Buttons.ToString();
        RenderMenu(player, state);
    }

    private void CloseMenu(CCSPlayerController player)
    {
        _menuStates.Remove(player.Slot);
        SetMenuFrozen(player, false);
        player.PrintToCenter(" ");
    }

    private void SetMenuFrozen(CCSPlayerController player, bool frozen)
    {
        if (player.PlayerPawn?.Value == null) return;
        if (frozen)
        {
            if (!_savedPlayerSpeed.ContainsKey(player.Slot))
                _savedPlayerSpeed[player.Slot] = player.PlayerPawn.Value.VelocityModifier;
            _frozenPlayerSlots.Add(player.Slot);
            player.PlayerPawn.Value.VelocityModifier = 0f;
            return;
        }
        _frozenPlayerSlots.Remove(player.Slot);
        if (_savedPlayerSpeed.TryGetValue(player.Slot, out var speed))
        {
            Server.NextFrame(() =>
            {
                if (player.IsValid && player.PlayerPawn?.Value != null)
                    player.PlayerPawn.Value.VelocityModifier = speed;
                _savedPlayerSpeed.Remove(player.Slot);
            });
        }
    }

    private void RenderCurrent(CCSPlayerController player)
    {
        if (_menuStates.TryGetValue(player.Slot, out var state))
            RenderMenu(player, state);
    }

    private static void RenderMenu(CCSPlayerController player, SnowMenuState state)
    {
        var menu = state.ActiveMenu;
        if (menu == null) return;
        const int visible = 5;
        int total = menu.Options.Count;
        int selected = Math.Clamp(state.SelectedIndex, 0, Math.Max(0, total - 1));
        int start = Math.Max(0, selected - visible / 2);
        if (start + visible > total) start = Math.Max(0, total - visible);
        int end = Math.Min(total, start + visible);
        var html = new System.Text.StringBuilder();
        html.Append($"<b><font color='red' class='fontSize-m'>{menu.Title}</font></b> <font color='yellow' class='fontSize-sm'>{(total == 0 ? 0 : selected + 1)}</font>/<font color='orange' class='fontSize-sm'>{total}</font><br>");
        for (int i = start; i < end; i++)
        {
            var selectedLine = i == selected;
            var color = selectedLine ? "#9acd32" : "white";
            var label = menu.Options[i].Text.Replace("<", "&lt;").Replace(">", "&gt;");
            html.Append(selectedLine
                ? $"<b><font color='yellow'>►[</font> <font color='{color}' class='fontSize-m'>{label}</font> <font color='yellow'>]◄</font></b><br>"
                : $"<font color='{color}' class='fontSize-m'>{label}</font><br>");
        }
        html.Append("<font color='#ff3333' class='fontSize-sm'>Навигация: <font color='#f5a142'>[W/S]</font> | Выбрать: <font color='#f5a142'>[E]</font> | Назад: <font color='#f5a142'>[A]</font> | Выход: <font color='#f5a142'>[R]</font></font>");
        player.PrintToCenterHtml(html.ToString());
    }

    private void ChangeTransform(CCSPlayerController player, float dx, float dy, float dz, float dp, float dyaw, float dr)
    {
        if (!IsAdmin(player) || !TryGetSelected(player, out var item, out _))
            return;
        item.X += dx; item.Y += dy; item.Z += dz;
        item.Pitch += dp; item.Yaw += dyaw; item.Roll += dr;
        ApplyTransform(item);
        SaveMapDecorations();
        RenderCurrent(player);
    }

    private void ChangeRotation(CCSPlayerController player, string axis, float delta)
    {
        if (!IsAdmin(player) || !TryGetSelected(player, out var item, out _))
            return;
        switch (axis)
        {
            case "X": item.Pitch += delta; break;
            case "Y": item.Yaw += delta; break;
            case "Z": item.Roll += delta; break;
        }
        ApplyTransform(item);
        SaveMapDecorations();
        RenderCurrent(player);
    }

    private static void ApplyTransform(DecorationInstance item)
    {
        if (item.Entity == null || !item.Entity.IsValid)
            return;
        item.Entity.Teleport(new Vector(item.X, item.Y, item.Z), new QAngle(item.Pitch, item.Yaw, item.Roll), null);
    }

    private void DeleteSelectedDecoration(CCSPlayerController player)
    {
        if (!IsAdmin(player) || !TryGetSelected(player, out var item, out var index))
            return;
        if (item.Entity != null && item.Entity.IsValid)
            item.Entity.Remove();
        _decorations.RemoveAt(index);
        _insideDecorationSince.Clear();
        _selectedBySlot.Remove(player.Slot);
        foreach (var slot in _selectedBySlot.Keys.ToArray())
            if (_selectedBySlot[slot] > index) _selectedBySlot[slot]--;
        SaveMapDecorations();
        player.PrintToChat("[Snow] Объект удалён.");
        OpenDecorationList(player);
    }

    private bool TryGetSelected(CCSPlayerController player, out DecorationInstance item, out int index)
    {
        item = null!;
        index = -1;
        if (!_selectedBySlot.TryGetValue(player.Slot, out index) || index < 0 || index >= _decorations.Count)
            return false;
        item = _decorations[index];
        return item.Entity != null && item.Entity.IsValid;
    }

    private static bool TryGetPawn(CCSPlayerController player, out CCSPlayerPawn pawn)
    {
        pawn = null!;
        var handle = player.PlayerPawn;
        if (handle == null || !handle.IsValid || handle.Value == null || !handle.Value.IsValid)
            return false;
        pawn = handle.Value;
        return true;
    }

    private static string GetKindName(string kind) => kind switch
    {
        "tree" => "🎄 Ёлка",
        "garland" => "💡 Гирлянда",
        "gift" => "🎁 Подарок",
        "snowman" => "⛄ Снеговик",
        _ => kind
    };

    private bool SpawnDecoration(string kind, string model, Vector position, QAngle rotation)
    {
        if (string.IsNullOrWhiteSpace(model))
            return false;
        var entity = Utilities.CreateEntityByName<CDynamicProp>("prop_dynamic");
        if (entity == null)
            return false;
        entity.SetModel(model);
        entity.DispatchSpawn();
        // Decorations are visual-only: players must be able to walk through every model.
        entity.AcceptInput("DisableCollision");
        entity.AcceptInput("SetEnableCollisions", null, null, "false");
        entity.Teleport(position, rotation, null);
        _decorations.Add(new DecorationInstance
        {
            Kind = kind, Model = model,
            X = position.X, Y = position.Y, Z = position.Z,
            Pitch = rotation.X, Yaw = rotation.Y, Roll = rotation.Z,
            Entity = entity
        });
        return true;
    }

    private void LoadMapDecorations(string mapName)
    {
        RemoveAllDecorations();
        var dataPath = GetMapDataPath(mapName);
        if (!File.Exists(dataPath))
        {
            Logger.LogInformation("No saved Snow decorations for map {MapName} at {DataPath}.", mapName, dataPath);
            return;
        }

        try
        {
            var entries = JsonSerializer.Deserialize<List<DecorationData>>(File.ReadAllText(dataPath), JsonOptions());
            if (entries == null || entries.Count == 0)
            {
                Logger.LogInformation("Snow decoration file for map {MapName} is empty.", mapName);
                return;
            }

            var loaded = 0;
            foreach (var item in entries)
            {
                if (SpawnDecoration(item.Kind, item.Model, new Vector(item.X, item.Y, item.Z),
                    new QAngle(item.Pitch, item.Yaw, item.Roll)))
                    loaded++;
                else
                    Logger.LogWarning("Failed to spawn Snow decoration {Kind} ({Model}) on map {MapName}.",
                        item.Kind, item.Model, mapName);
            }

            Logger.LogInformation("Loaded {LoadedCount}/{TotalCount} Snow decorations for map {MapName}.",
                loaded, entries.Count, mapName);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load decorations for map {MapName} from {DataPath}.", mapName, dataPath);
        }
    }

    private void SaveMapDecorations()
    {
        try
        {
            var directory = Path.GetDirectoryName(MapDataPath);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            var data = _decorations.Select(x => new DecorationData
            {
                Kind = x.Kind, Model = x.Model,
                X = x.X, Y = x.Y, Z = x.Z,
                Pitch = x.Pitch, Yaw = x.Yaw, Roll = x.Roll
            }).ToList();
            File.WriteAllText(MapDataPath, JsonSerializer.Serialize(data, JsonOptions()));
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to save decorations for map {MapName}.", Server.MapName);
        }
    }

    private void RemoveAllDecorations()
    {
        _insideDecorationSince.Clear();
        foreach (var item in _decorations)
            if (item.Entity != null && item.Entity.IsValid)
                item.Entity.Remove();
        _decorations.Clear();
    }

    private sealed class SnowMenu
    {
        public string Title { get; }
        public List<SnowMenuOption> Options { get; } = new();
        public SnowMenu(string title) => Title = title;
        public SnowMenu Add(string text, Action<CCSPlayerController> action) { Options.Add(new SnowMenuOption(text, action)); return this; }
    }
    private sealed record SnowMenuOption(string Text, Action<CCSPlayerController> Action);
    private sealed class SnowMenuState
    {
        public SnowMenu? ActiveMenu { get; set; }
        public Stack<SnowMenu> History { get; } = new();
        public int SelectedIndex { get; set; }
        public string PreviousButtons { get; set; } = string.Empty;
        public DateTime OpenedAt { get; set; }
        public DateTime LastInput { get; set; }
    }

    private sealed class SnowConfig
    {
        public SnowConfig() { }
        public bool SnowEnabled { get; set; } = true;
        public string SnowParticle { get; set; } = "particles/reztop/snowing/snowing.vpcf";
        public float SnowHeight { get; set; } = 300f;
        public string TreeModel { get; set; } = "";
        public string GarlandModel { get; set; } = "";
        public string GiftModel { get; set; } = "";
        public string SnowmanModel { get; set; } = "";
    }

    private class DecorationData
    {
        public string Kind { get; set; } = "";
        public string Model { get; set; } = "";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Pitch { get; set; }
        public float Yaw { get; set; }
        public float Roll { get; set; }
    }

    private sealed class DecorationInstance : DecorationData
    {
        public CDynamicProp? Entity { get; set; }
    }

    private sealed class TeleportPointData
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float Pitch { get; set; }
        public float Yaw { get; set; }
        public float Roll { get; set; }
    }
}