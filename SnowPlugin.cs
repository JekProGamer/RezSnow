using System.Text.Json;
using Microsoft.Extensions.Logging;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace Snow;

public sealed class SnowPlugin : BasePlugin
{
    public override string ModuleName => "Snow";
    public override string ModuleVersion => "2.1.1";
    public override string ModuleAuthor => "RezTop";
    public override string ModuleDescription => "Christmas decorations and snowfall for CS2";

    private SnowConfig _config = new();
    private readonly Dictionary<int, CParticleSystem> _playerSnow = new();
    private readonly List<DecorationInstance> _decorations = new();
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
            RemoveSnow(ev.Userid.Slot);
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

        var angles = pawn.EyeAngles;
        var position = new Vector(origin.X, origin.Y, origin.Z + _config.SnowHeight);
        particle.Teleport(position, angles);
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
        {
            if (particle != null && particle.IsValid)
                particle.Remove();
        }
        _playerSnow.Clear();
    }

    [ConsoleCommand("css_snow_add", "Place a Christmas tree, garland, gift or snowman in front of you.")]
    [RequiresPermissions("@css/root")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_AND_SERVER)]
    public void AddDecoration(CCSPlayerController? player, CommandInfo command)
    {
        if (player == null || !player.IsValid)
            return;

        var kind = command.GetArg(1).Trim().ToLowerInvariant();
        var model = kind switch
        {
            "tree" => _config.TreeModel,
            "garland" => _config.GarlandModel,
            "gift" => _config.GiftModel,
            "snowman" => _config.SnowmanModel,
            _ => string.Empty
        };

        if (string.IsNullOrWhiteSpace(model))
        {
            player.PrintToChat("[Snow] Укажи tree, garland, gift или snowman и проверь путь модели в config.json.");
            return;
        }

        var pawnHandle = player.PlayerPawn;
        if (pawnHandle == null || !pawnHandle.IsValid)
            return;
        var pawn = pawnHandle.Value;
        if (pawn == null || !pawn.IsValid)
            return;

        var pawnOrigin = pawn.AbsOrigin;
        if (pawnOrigin == null)
            return;

        var yaw = pawn.EyeAngles.Y * Math.PI / 180.0;
        var position = new Vector(
            pawnOrigin.X + (float)Math.Cos(yaw) * 100f,
            pawnOrigin.Y + (float)Math.Sin(yaw) * 100f,
            pawnOrigin.Z
        );
        var rotation = new QAngle(0f, pawn.EyeAngles.Y, 0f);

        if (SpawnDecoration(kind, model, position, rotation))
        {
            SaveMapDecorations();
            player.PrintToChat($"[Snow] Размещено: {kind}");
        }
    }

    [ConsoleCommand("css_snow_remove", "Remove the most recently placed Christmas decoration.")]
    [RequiresPermissions("@css/root")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_AND_SERVER)]
    public void RemoveLastDecoration(CCSPlayerController? player, CommandInfo command)
    {
        if (_decorations.Count == 0)
        {
            player?.PrintToChat("[Snow] На карте нет размещённых объектов.");
            return;
        }

        var last = _decorations[^1];
        if (last.Entity != null && last.Entity.IsValid)
            last.Entity.Remove();
        _decorations.RemoveAt(_decorations.Count - 1);
        SaveMapDecorations();
        player?.PrintToChat("[Snow] Последний объект удалён.");
    }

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
        {
            if (item.Entity != null && item.Entity.IsValid)
                item.Entity.Remove();
        }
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
        public DecorationData() { }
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