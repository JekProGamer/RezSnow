using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Menu;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace Snow;

/// <summary>
/// Персональные снежные эффекты с настройками игрока и сохранением в SQLite.
/// </summary>
public sealed class SnowPlugin : BasePlugin
{
    private readonly Dictionary<ulong, SnowPreferences> _preferences = new();
    private readonly Dictionary<ulong, ParticleEntry> _particles = new();
    private SnowConfig _config = new();
    private string _databasePath = string.Empty;

    public override string ModuleName => "Snow";
    public override string ModuleVersion => "0.2.1";
    public override string ModuleAuthor => "mentflashka";
    public override string ModuleDescription => "Персональные снежные эффекты для CS2";

    public override void Load(bool hotReload)
    {
        base.Load(hotReload);

        LoadConfig();
        _databasePath = Path.Combine(ModuleDirectory, _config.DatabaseFile);
        InitializeDatabase();

        AddCommand("css_snow", "Открыть меню персонального снега", OnSnowCommand);

        RegisterListener<Listeners.OnClientAuthorized>((slot, steamId) =>
        {
            if (steamId.SteamId64 != 0)
                GetPreferences(steamId.SteamId64);
        });

        RegisterListener<Listeners.CheckTransmit>(OnCheckTransmit);
        AddTimer(Math.Clamp(_config.PositionUpdateInterval, 0.05f, 2.0f),
            UpdateParticles, TimerFlags.REPEAT);

        Logger.LogInformation("[Snow] Загружен. HotReload: {HotReload}", hotReload);
        Logger.LogInformation("[Snow] Для отображения пользовательского эффекта клиентам требуется Workshop-аддон с ресурсами Particle.");
    }

    public override void Unload(bool hotReload)
    {
        foreach (var entry in _particles.Values)
        {
            if (entry.Entity.IsValid)
                entry.Entity.Remove();
        }

        _particles.Clear();
        base.Unload(hotReload);
    }

    private void LoadConfig()
    {
        var configPath = Path.Combine(ModuleDirectory, "config.json");

        try
        {
            if (File.Exists(configPath))
            {
                _config = JsonSerializer.Deserialize<SnowConfig>(
                    File.ReadAllText(configPath),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new SnowConfig();
            }
            else
            {
                File.WriteAllText(configPath, JsonSerializer.Serialize(
                    _config, new JsonSerializerOptions { WriteIndented = true }));
            }
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "[Snow] Не удалось прочитать config.json. Используются настройки по умолчанию.");
            _config = new SnowConfig();
        }

        _config.PositionUpdateInterval = Math.Clamp(_config.PositionUpdateInterval, 0.05f, 2.0f);
        if (string.IsNullOrWhiteSpace(_config.DatabaseFile))
            _config.DatabaseFile = "snow.sqlite";
    }

    private void InitializeDatabase()
    {
        Directory.CreateDirectory(ModuleDirectory);

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS PlayerSnow (
                SteamId TEXT PRIMARY KEY,
                Enabled INTEGER NOT NULL DEFAULT 0,
                Mode TEXT NOT NULL DEFAULT 'Local'
            );
            """;
        command.ExecuteNonQuery();
    }

    private SnowPreferences GetPreferences(ulong steamId)
    {
        if (_preferences.TryGetValue(steamId, out var cached))
            return cached;

        var preferences = new SnowPreferences
        {
            Mode = string.Equals(_config.DefaultMode, "Global", StringComparison.OrdinalIgnoreCase)
                ? SnowMode.Global
                : SnowMode.Local
        };

        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT Enabled, Mode FROM PlayerSnow WHERE SteamId = $steamId;";
        command.Parameters.AddWithValue("$steamId", steamId.ToString());

        using var reader = command.ExecuteReader();
        if (reader.Read())
        {
            preferences.Enabled = reader.GetInt32(0) == 1;
            preferences.Mode = string.Equals(reader.GetString(1), "Global", StringComparison.OrdinalIgnoreCase)
                ? SnowMode.Global
                : SnowMode.Local;
        }

        _preferences[steamId] = preferences;
        return preferences;
    }

    private void SavePreferences(ulong steamId, SnowPreferences preferences)
    {
        using var connection = new SqliteConnection($"Data Source={_databasePath}");
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO PlayerSnow (SteamId, Enabled, Mode)
            VALUES ($steamId, $enabled, $mode)
            ON CONFLICT(SteamId) DO UPDATE SET
                Enabled = excluded.Enabled,
                Mode = excluded.Mode;
            """;
        command.Parameters.AddWithValue("$steamId", steamId.ToString());
        command.Parameters.AddWithValue("$enabled", preferences.Enabled ? 1 : 0);
        command.Parameters.AddWithValue("$mode", preferences.Mode.ToString());
        command.ExecuteNonQuery();
    }

    private void OnSnowCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (player is null || !player.IsValid || player.SteamID == 0)
            return;

        OpenMenu(player);
    }

    private void OpenMenu(CCSPlayerController player)
    {
        var preferences = GetPreferences(player.SteamID);
        var menu = new CenterHtmlMenu("❄ Персональный снег ❄", this)
        {
            TitleColor = "cyan",
            EnabledColor = "green",
            DisabledColor = "grey",
            ExitButton = true
        };

        menu.AddMenuOption(
            $"Снег: {(preferences.Enabled ? "ВКЛЮЧЁН" : "ВЫКЛЮЧЕН")}",
            (p, _) =>
            {
                var current = GetPreferences(p.SteamID);
                current.Enabled = !current.Enabled;
                SavePreferences(p.SteamID, current);
                ApplyPreferences(p);
                p.PrintToChat(current.Enabled
                    ? "[Snow] Персональный снег включён."
                    : "[Snow] Персональный снег выключен.");
                OpenMenu(p);
            });

        menu.AddMenuOption(
            $"Режим: {(preferences.Mode == SnowMode.Local ? "Рядом со мной" : "По всей карте (личный)")}",
            (p, _) =>
            {
                var current = GetPreferences(p.SteamID);
                current.Mode = current.Mode == SnowMode.Local ? SnowMode.Global : SnowMode.Local;
                SavePreferences(p.SteamID, current);
                ApplyPreferences(p);
                p.PrintToChat(current.Mode == SnowMode.Local
                    ? "[Snow] Выбран локальный снег."
                    : "[Snow] Выбран персональный глобальный снег.");
                OpenMenu(p);
            });

        menu.AddMenuOption("Выключить снег", (p, _) =>
        {
            var current = GetPreferences(p.SteamID);
            current.Enabled = false;
            SavePreferences(p.SteamID, current);
            ApplyPreferences(p);
            p.PrintToChat("[Snow] Снег выключен. Настройка сохранена.");
            OpenMenu(p);
        });

        menu.Open(player);
    }

    private void ApplyPreferences(CCSPlayerController player)
    {
        var preferences = GetPreferences(player.SteamID);
        if (!preferences.Enabled)
            RemoveParticle(player.SteamID);

        // Enabled effects are created by the repeating timer once the player's pawn is available.
    }

    private void UpdateParticles()
    {
        var activeSteamIds = new HashSet<ulong>();

        foreach (var player in Utilities.GetPlayers())
        {
            if (!player.IsValid || player.SteamID == 0)
                continue;

            var preferences = GetPreferences(player.SteamID);
            if (!preferences.Enabled)
                continue;

            var pawn = player.PlayerPawn.Value;
            if (pawn is null || !pawn.IsValid)
                continue;

            var origin = pawn.AbsOrigin;
            if (origin is null)
                continue;

            activeSteamIds.Add(player.SteamID);

            var isGlobal = preferences.Mode == SnowMode.Global;
            var particlePath = isGlobal ? _config.GlobalParticlePath : _config.LocalParticlePath;
            var heightOffset = isGlobal ? _config.GlobalHeightOffset : _config.LocalHeightOffset;
            var pawnHandle = pawn.EntityHandle.Raw;

            if (!_particles.TryGetValue(player.SteamID, out var entry) ||
                !entry.Entity.IsValid ||
                !string.Equals(entry.Path, particlePath, StringComparison.OrdinalIgnoreCase) ||
                entry.HeightOffset != heightOffset ||
                entry.ParentPawnHandle != pawnHandle)
            {
                RemoveParticle(player.SteamID);
                entry = CreateParticle(player.SteamID, pawn, particlePath, heightOffset);
                if (entry is null)
                    continue;

                _particles[player.SteamID] = entry;
            }
        }

        foreach (var steamId in _particles.Keys.Where(id => !activeSteamIds.Contains(id)).ToArray())
        {
            var player = Utilities.GetPlayerFromSteamId64(steamId);
            if (player is null || !player.IsValid || !GetPreferences(steamId).Enabled)
                RemoveParticle(steamId);
        }
    }

    private ParticleEntry? CreateParticle(
        ulong ownerSteamId,
        CCSPlayerPawn pawn,
        string particlePath,
        float heightOffset)
    {
        if (string.IsNullOrWhiteSpace(particlePath))
        {
            Logger.LogWarning("[Snow] Путь к particle effect не задан в config.json.");
            return null;
        }

        var origin = pawn.AbsOrigin;
        if (origin is null)
            return null;

        var particle = Utilities.CreateEntityByName<CParticleSystem>("info_particle_system");
        if (particle is null)
        {
            Logger.LogError("[Snow] Не удалось создать info_particle_system.");
            return null;
        }

        particle.EffectName = particlePath;
        particle.StartActive = true;
        particle.Teleport(
            new Vector(origin.X, origin.Y, origin.Z + heightOffset),
            null,
            null);
        particle.DispatchSpawn();

        // Повторяем рабочую последовательность из оригинального Snow от Pisex:
        // сначала создаём и размещаем particle, затем назначаем игрока родителем.
        particle.AcceptInput("SetParent", pawn, particle, "!activator");
        particle.AcceptInput("Start");

        Logger.LogInformation(
            "[Snow] Создан и привязан эффект {Path} к Pawn {PawnHandle} игрока SteamID {SteamId}",
            particlePath,
            pawn.EntityHandle.Raw,
            ownerSteamId);

        return new ParticleEntry(particle, particlePath, heightOffset, pawn.EntityHandle.Raw);
    }

    private void RemoveParticle(ulong steamId)
    {
        if (!_particles.Remove(steamId, out var entry))
            return;

        if (entry.Entity.IsValid)
            entry.Entity.Remove();
    }

    private void OnCheckTransmit(CCheckTransmitInfoList infoList)
    {
        foreach (var (info, viewer) in infoList)
        {
            if (viewer is null || !viewer.IsValid)
                continue;

            foreach (var (ownerSteamId, entry) in _particles)
            {
                if (!entry.Entity.IsValid || ownerSteamId == viewer.SteamID)
                    continue;

                info.TransmitEntities.Remove(entry.Entity);
            }
        }
    }

    private sealed class SnowConfig
    {
        public string ParticlePath { get; set; } = "particles/kolka/snow_more_snow.vpcf";
        public string LocalParticlePath { get; set; } = "particles/kolka/snow_more_snow.vpcf";
        public string GlobalParticlePath { get; set; } = "particles/kolka/snow_more_snow.vpcf";
        public string DefaultMode { get; set; } = "Local";
        public float BaseDensity { get; set; } = 1.0f;
        public float PositionUpdateInterval { get; set; } = 0.25f;
        public float LocalHeightOffset { get; set; } = 96.0f;
        public float GlobalHeightOffset { get; set; } = 256.0f;
        public string DatabaseFile { get; set; } = "snow.sqlite";
    }

    private sealed class SnowPreferences
    {
        public bool Enabled { get; set; }
        public SnowMode Mode { get; set; } = SnowMode.Local;
    }

    private enum SnowMode
    {
        Local,
        Global
    }

    private sealed record ParticleEntry(
        CParticleSystem Entity,
        string Path,
        float HeightOffset,
        uint ParentPawnHandle);
}
