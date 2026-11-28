using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using Microsoft.Extensions.Logging;

namespace Snow;

/// <summary>
/// Основной класс плагина Snow для персональных снежных эффектов в CS2.
/// </summary>
public sealed class SnowPlugin : BasePlugin
{
    /// <summary>Название модуля CounterStrikeSharp.</summary>
    public override string ModuleName => "Snow";

    /// <summary>Версия плагина.</summary>
    public override string ModuleVersion => "0.1.0";

    /// <summary>Автор плагина.</summary>
    public override string ModuleAuthor => "mentflashka";

    /// <summary>Описание плагина.</summary>
    public override string ModuleDescription => "Персональные снежные эффекты для CS2";

    /// <summary>Регистрирует плагин и его команды.</summary>
    /// <param name="hotReload">Загружен ли плагин повторно без перезапуска сервера.</param>
    public override void Load(bool hotReload)
    {
        base.Load(hotReload);

        Logger.LogInformation(
            "[Snow] Плагин зарегистрирован. HotReload: {HotReload}",
            hotReload);

        AddCommand("css_snow", "Открыть меню персонального снега", OnSnowCommand);
    }

    /// <summary>Обрабатывает команду открытия меню снега.</summary>
    /// <param name="player">Игрок, вызвавший команду; может быть null из консоли.</param>
    /// <param name="command">Информация о вызванной команде.</param>
    private void OnSnowCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (player is null || !player.IsValid)
        {
            Logger.LogInformation("[Snow] Команда css_snow вызвана из консоли сервера.");
            return;
        }

        // Временное диагностическое сообщение до реализации полноценного меню.
        player.PrintToChat("[Snow] Плагин загружен. Меню снега ещё находится в разработке.");
    }
}
