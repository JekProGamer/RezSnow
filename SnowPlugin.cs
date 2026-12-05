using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Capabilities;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using WASDSharedAPI;

namespace Snow;

public sealed class SnowPlugin : BasePlugin
{
    public override string ModuleName => "Snow";
    public override string ModuleVersion => "2.2.0";
    public override string ModuleAuthor => "RezTop";
    public override string ModuleDescription => "Christmas decorations, snowfall and admin editor";

    private readonly PluginCapability<IWasdMenuManager> _menuCapability = new("wasdmenu:manager");
    private IWasdMenuManager? _menus;
    private SnowConfig _config = new();
    private readonly Dictionary<int, CParticleSystem> _playerSnow = new();
    private readonly List<DecorationInstance> _decorations = new();
    private readonly Dictionary<int, int> _selectedBySlot = new();
    private readonly Dictionary<int, float> _moveStepBySlot = new();
    private readonly Dictionary<int, float> _rotateStepBySlot = new();

    private string ConfigPath => Path.Combine(ModuleDirectory, "config.json");
    private string MapDataPath => Path.Combine(ModuleDirectory, "map_data", $"{Server.MapName}.json");

    public override void Load(bool hotReload)
    {
        LoadConfig();
        RegisterListener<Listeners.OnServerPrecacheResources>(OnServerPrecacheResources);
        RegisterListener<Listeners.OnMapStart>(OnMapStart);
        RegisterListener<Listeners.OnMapEnd>(OnMapEnd);
        RegisterEventHandler<EventPlayerSpawn>(OnPlayerSpawn);
        RegisterEventHandler<EventPlayerConnectFull>(OnPlayerConnectFull);
        RegisterEventHandler<EventPlayerDeath>(OnPlayerDeath);
        RegisterEventHandler<EventPlayerDisconnect>(OnPlayerDisconnect, HookMode.Pre);
        if (hotReload)
            Server.NextFrame(LoadMapDecorations);
    }

    public override void OnAllPluginsLoaded(bool hotReload)
    {
        _menus = _menuCapability.Get();
        if (_menus == null)
            Logger.LogError("WASDMenuAPI capability wasdmenu:manager not found. The !snowadm editor will be unavailable.");
    }

    public override void Unload(bool hotReload)
    {
        RemoveAllSnow();
        RemoveAllDecorations();
        RemoveListener<Listeners.OnServerPrecacheResources>(OnServerPrecacheResources);
        RemoveListener<Listeners.OnMapStart>(OnMapStart);
        RemoveListener<Listeners.OnMapEnd>(OnMapEnd);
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

    private static void AddResourceIfSet(ResourceManifest manifest, string path)
    {
        if (!string.IsNullOrWhiteSpace(path))
            manifest.AddResource(path);
    }

    private void OnMapStart(string mapName) => Server.NextFrame(LoadMapDecorations);

    private void OnMapEnd()
    {
        RemoveAllSnow();
        RemoveAllDecorations();
        _selectedBySlot.Clear();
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
        if (player == null || !player.IsValid)
            return HookResult.Continue;
        Server.NextFrame(() => ApplySnow(player));
        return HookResult.Continue;
    }

    private HookResult OnPlayerDeath(EventPlayerDeath ev, GameEventInfo info)
    {
        if (ev.Userid != null)
            RemoveSnow(ev.Userid.Slot);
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
        }
        return HookResult.Continue;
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
        if (!IsAdmin(player))
            return;
        if (_menus == null)
        {
            player!.PrintToChat("[Snow] WASDMenuAPI не загружен. Проверь, что плагин WASDMenuAPI включён.");
            return;
        }
        _moveStepBySlot.TryAdd(player!.Slot, 5f);
        _rotateStepBySlot.TryAdd(player.Slot, 15f);
        OpenMainMenu(player);
    }

    private void OpenMainMenu(CCSPlayerController player)
    {
        if (!IsAdmin(player) || _menus == null)
            return;
        var menu = _menus.CreateMenu("❄ Snow Editor");
        menu.Add("Создать объект", (p, _) => OpenModelMenu(p));
        menu.Add("Выбрать установленный объект", (p, _) => OpenDecorationList(p));
        menu.Add("Сохранить все объекты", (p, _) =>
        {
            if (!IsAdmin(p)) return;
            SaveMapDecorations();
            p.PrintToChat("[Snow] Объекты сохранены для этой карты.");
            OpenMainMenu(p);
        });
        menu.Add("Закрыть", (p, _) => _menus.CloseMenu(p));
        _menus.OpenMainMenu(player, menu);
    }

    private void OpenModelMenu(CCSPlayerController player)
    {
        if (!IsAdmin(player) || _menus == null)
            return;
        var menu = _menus.CreateMenu("Выбери модель");
        AddModelChoice(menu, player, "🎄 Ёлка", "tree", _config.TreeModel);
        AddModelChoice(menu, player, "💡 Гирлянда", "garland", _config.GarlandModel);
        AddModelChoice(menu, player, "🎁 Подарок", "gift", _config.GiftModel);
        AddModelChoice(menu, player, "⛄ Снеговик", "snowman", _config.SnowmanModel);
        menu.Add("Назад", (p, _) => OpenMainMenu(p));
        _menus.OpenMainMenu(player, menu);
    }

    private void AddModelChoice(IWasdMenu menu, CCSPlayerController player, string title, string kind, string model)
    {
        if (string.IsNullOrWhiteSpace(model))
        {
            menu.Add($"{title} — путь не задан", (p, _) =>
            {
                p.PrintToChat("[Snow] Укажи путь модели в config.json и перезапусти карту.");
                OpenModelMenu(p);
            });
            return;
        }
        menu.Add(title, (p, _) => CreateDecoration(p, kind, model));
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
        _selectedBySlot[player.Slot] = index;
        player.PrintToChat("[Snow] Объект создан перед тобой. Настрой его положение и нажми «Сохранить».");
        OpenTransformMenu(player);
    }

    private void OpenDecorationList(CCSPlayerController player)
    {
        if (!IsAdmin(player) || _menus == null)
            return;
        var menu = _menus.CreateMenu("Объекты на этой карте");
        for (var i = 0; i < _decorations.Count; i++)
        {
            var index = i;
            var item = _decorations[index];
            menu.Add($"{GetKindName(item.Kind)} #{index + 1}", (p, _) =>
            {
                if (!IsAdmin(p)) return;
                _selectedBySlot[p.Slot] = index;
                OpenTransformMenu(p);
            });
        }
        if (_decorations.Count == 0)
            menu.Add("На карте пока нет объектов", (p, _) => OpenMainMenu(p));
        menu.Add("Назад", (p, _) => OpenMainMenu(p));
        _menus.OpenMainMenu(player, menu);
    }

    private void OpenTransformMenu(CCSPlayerController player)
    {
        if (!IsAdmin(player) || _menus == null)
            return;
        if (!TryGetSelected(player, out var item, out var index))
        {
            OpenDecorationList(player);
            return;
        }

        _moveStepBySlot.TryGetValue(player.Slot, out var moveStep);
        _rotateStepBySlot.TryGetValue(player.Slot, out var rotateStep);
        if (moveStep <= 0) moveStep = 5f;
        if (rotateStep <= 0) rotateStep = 15f;

        var menu = _menus.CreateMenu($"{GetKindName(item.Kind)} #{index + 1}");
        menu.Add($"Позиция X:{item.X:0.0} Y:{item.Y:0.0} Z:{item.Z:0.0}", (p, _) =>
        {
            p.PrintToChat($"[Snow] X={item.X:0.0} Y={item.Y:0.0} Z={item.Z:0.0} | Pitch={item.Pitch:0} Yaw={item.Yaw:0} Roll={item.Roll:0}");
            OpenTransformMenu(p);
        });
        menu.Add("X −", (p, _) => ChangeTransform(p, -moveStep, 0, 0, 0, 0, 0));
        menu.Add("X +", (p, _) => ChangeTransform(p, moveStep, 0, 0, 0, 0, 0));
        menu.Add("Y −", (p, _) => ChangeTransform(p, 0, -moveStep, 0, 0, 0, 0));
        menu.Add("Y +", (p, _) => ChangeTransform(p, 0, moveStep, 0, 0, 0, 0));
        menu.Add("Z −", (p, _) => ChangeTransform(p, 0, 0, -moveStep, 0, 0, 0));
        menu.Add("Z +", (p, _) => ChangeTransform(p, 0, 0, moveStep, 0, 0, 0));
        menu.Add($"Вращение X − / + ({item.Pitch:0}°)", (p, _) => OpenRotationMenu(p, "X"));
        menu.Add($"Вращение Y − / + ({item.Yaw:0}°)", (p, _) => OpenRotationMenu(p, "Y"));
        menu.Add($"Вращение Z − / + ({item.Roll:0}°)", (p, _) => OpenRotationMenu(p, "Z"));
        menu.Add($"Шаг перемещения: {moveStep:0.##}", (p, _) => OpenStepMenu(p, false));
        menu.Add($"Шаг вращения: {rotateStep:0.##}°", (p, _) => OpenStepMenu(p, true));
        menu.Add("Сохранить объект", (p, _) =>
        {
            if (!IsAdmin(p)) return;
            SaveMapDecorations();
            p.PrintToChat("[Snow] Положение объекта сохранено.");
            OpenTransformMenu(p);
        });
        menu.Add("Удалить объект", (p, _) => DeleteSelectedDecoration(p));
        menu.Add("К списку объектов", (p, _) => OpenDecorationList(p));
        menu.Add("Главное меню", (p, _) => OpenMainMenu(p));
        _menus.OpenMainMenu(player, menu);
    }

    private void OpenRotationMenu(CCSPlayerController player, string axis)
    {
        if (!IsAdmin(player) || _menus == null || !TryGetSelected(player, out _, out _))
            return;
        var step = _rotateStepBySlot.TryGetValue(player.Slot, out var value) && value > 0 ? value : 15f;
        var menu = _menus.CreateMenu($"Вращение по {axis}");
        menu.Add($"{axis} −{step:0.##}°", (p, _) => ChangeRotation(p, axis, -step));
        menu.Add($"{axis} +{step:0.##}°", (p, _) => ChangeRotation(p, axis, step));
        menu.Add("Назад к объекту", (p, _) => OpenTransformMenu(p));
        _menus.OpenMainMenu(player, menu);
    }

    private void OpenStepMenu(CCSPlayerController player, bool rotation)
    {
        if (!IsAdmin(player) || _menus == null)
            return;
        var menu = _menus.CreateMenu(rotation ? "Шаг вращения" : "Шаг перемещения");
        foreach (var step in rotation ? new[] { 1f, 5f, 15f, 45f, 90f } : new[] { 0.5f, 1f, 5f, 10f, 25f, 50f })
        {
            var selected = step;
            menu.Add(rotation ? $"{selected:0.##}°" : $"{selected:0.##} units", (p, _) =>
            {
                if (!IsAdmin(p)) return;
                if (rotation) _rotateStepBySlot[p.Slot] = selected;
                else _moveStepBySlot[p.Slot] = selected;
                OpenTransformMenu(p);
            });
        }
        menu.Add("Назад", (p, _) => OpenTransformMenu(p));
        _menus.OpenMainMenu(player, menu);
    }

    private void ChangeTransform(CCSPlayerController player, float dx, float dy, float dz, float dp, float dyaw, float dr)
    {
        if (!IsAdmin(player) || !TryGetSelected(player, out var item, out _))
            return;
        item.X += dx; item.Y += dy; item.Z += dz;
        item.Pitch += dp; item.Yaw += dyaw; item.Roll += dr;
        ApplyTransform(item);
        OpenTransformMenu(player);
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
        OpenRotationMenu(player, axis);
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
        entity.AcceptInput("EnableCollision");
        entity.AcceptInput("SetEnableCollisions", null, null, "true");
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

    private void LoadMapDecorations()
    {
        RemoveAllDecorations();
        if (!File.Exists(MapDataPath))
            return;
        try
        {
            var entries = JsonSerializer.Deserialize<List<DecorationData>>(File.ReadAllText(MapDataPath), JsonOptions());
            if (entries == null)
                return;
            foreach (var item in entries)
                SpawnDecoration(item.Kind, item.Model, new Vector(item.X, item.Y, item.Z),
                    new QAngle(item.Pitch, item.Yaw, item.Roll));
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load decorations for map {MapName}.", Server.MapName);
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
        foreach (var item in _decorations)
            if (item.Entity != null && item.Entity.IsValid)
                item.Entity.Remove();
        _decorations.Clear();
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
}