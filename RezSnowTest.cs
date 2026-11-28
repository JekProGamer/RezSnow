using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Commands;
using Microsoft.Extensions.Logging;

namespace RezSnowTest;

/// <summary>
/// Основной класс тестовой сборки плагина RezSnowTest для персональных снежных эффектов в CS2.
/// </summary>
public sealed class RezSnowTestPlugin : BasePlugin
{
    /// <summary>
    /// Возвращает название модуля, отображаемое CounterStrikeSharp.
    /// </summary>
    public override string ModuleName => "RezSnowTest";

    /// <summary>
    /// Возвращает текущую версию плагина.
    /// </summary>
    public override string ModuleVersion => "0.1.0-test";

    /// <summary>
    /// Возвращает имя автора плагина.
    /// </summary>
    public override string ModuleAuthor => "mentflashka";

    /// <summary>
    /// Возвращает краткое описание назначения тестовой сборки.
    /// </summary>
    public override string ModuleDescription => "Тестовая сборка персональных снежных эффектов для CS2";

    /// <summary>
    /// Выполняет первоначальную регистрацию плагина и его команд.
    /// </summary>
    /// <param name="hotReload">
    /// Указывает, был ли плагин загружен повторно без перезапуска сервера.
    /// </param>
    public override void Load(bool hotReload)
    {
        base.Load(hotReload);

        Logger.LogInformation(
            "[RezSnowTest] Плагин зарегистрирован. HotReload: {HotReload}",
            hotReload);

        AddCommand("css_snow", "Открыть меню персонального снега", OnSnowCommand);
    }

    /// <summary>
    /// Обрабатывает команду открытия меню персонального снега.
    /// </summary>
    /// <param name="player">Игрок, вызвавший команду; может быть null при вызове из консоли.</param>
    /// <param name="command">Информация о вызванной команде.</param>
    private void OnSnowCommand(CCSPlayerController? player, CommandInfo command)
    {
        if (player is null || !player.IsValid)
        {
            Logger.LogInformation("[RezSnowTest] Команда css_snow вызвана из консоли сервера.");
            return;
        }

        // Пока выводим диагностическое подтверждение.
        // Полноценное персональное меню будет подключено отдельным этапом.
        player.PrintToChat("[RezSnowTest] Тестовая сборка загружена. Меню снега ещё находится в разработке.");
    }
}
