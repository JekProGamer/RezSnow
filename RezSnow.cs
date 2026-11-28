using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using Microsoft.Extensions.Logging;

namespace RezSnow;

/// <summary>
/// Минимальная точка входа RezSnow.
/// Этот этап нужен, чтобы CounterStrikeSharp обнаруживал DLL как плагин.
/// Снежные эффекты и меню будут добавляться после подтверждения успешной загрузки.
/// </summary>
public sealed class RezSnowPlugin : BasePlugin
{
    public override string ModuleName => "RezSnow";
    public override string ModuleVersion => "0.1.0";
    public override string ModuleAuthor => "mentflashka";
    public override string ModuleDescription => "Персональные снежные эффекты для CS2";

    public override void Load(bool hotReload)
    {
        base.Load(hotReload);

        Logger.LogInformation(
            "[RezSnow] Плагин зарегистрирован. HotReload: {HotReload}",
            hotReload);

        AddCommand("css_snow", "Открыть меню персонального снега", OnSnowCommand);
    }

    private void OnSnowCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (player is null || !player.IsValid)
        {
            Logger.LogInformation("[RezSnow] Команда css_snow вызвана из консоли сервера.");
            return;
        }

        // Пока выводим диагностическое подтверждение.
        // Полноценное персональное меню будет подключено отдельным этапом.
        player.PrintToChat("[RezSnow] Плагин загружен. Меню снега ещё находится в разработке.");
    }
}
