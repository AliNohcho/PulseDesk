using System;
using System.Collections.Generic;
using System.Globalization;

namespace PulseDesk.Services
{
    public static class Loc
    {
        private static string _current = "fr";
        private static readonly CultureInfo CultureFr = new CultureInfo("fr-FR");
        private static readonly CultureInfo CultureEn = new CultureInfo("en-GB");
        private static readonly CultureInfo CultureDe = new CultureInfo("de-DE");
        private static readonly CultureInfo CultureEs = new CultureInfo("es-ES");
        private static readonly CultureInfo CultureRu = new CultureInfo("ru-RU");

        private static readonly Dictionary<string, string[]> Strings = BuildStrings();

        public static string Current
        {
            get { return _current; }
            set { _current = NormalizeLang(value); }
        }

        public static string NormalizeLang(string lang)
        {
            if (string.IsNullOrWhiteSpace(lang)) return "fr";
            string s = lang.Trim().ToLowerInvariant();
            if (s.StartsWith("en")) return "en";
            if (s.StartsWith("de")) return "de";
            if (s.StartsWith("es")) return "es";
            if (s.StartsWith("ru")) return "ru";
            if (s.StartsWith("fr")) return "fr";
            return "fr";
        }

        public static CultureInfo GetDateCulture()
        {
            switch (_current)
            {
                case "en": return CultureEn;
                case "de": return CultureDe;
                case "es": return CultureEs;
                case "ru": return CultureRu;
                default: return CultureFr;
            }
        }

        public static string Get(string key)
        {
            string[] row;
            if (Strings.TryGetValue(key, out row))
            {
                int idx = GetLangIndex();
                if (idx >= 0 && idx < row.Length && !string.IsNullOrEmpty(row[idx]))
                    return row[idx];
                return row[0];
            }
            return key;
        }

        public static string Format(string key, params object[] args)
        {
            return string.Format(Get(key), args);
        }

        private static int GetLangIndex()
        {
            // Order in table: 0=fr, 1=en, 2=de, 3=es, 4=ru
            switch (_current)
            {
                case "en": return 1;
                case "de": return 2;
                case "es": return 3;
                case "ru": return 4;
                default: return 0;
            }
        }

        private static Dictionary<string, string[]> BuildStrings()
        {
            var d = new Dictionary<string, string[]>(StringComparer.Ordinal);

            // Header tooltips
            d["tip_edit_layout"] = new[] { "Réorganiser / déplacer les widgets", "Rearrange / move widgets", "Widgets anordnen / verschieben", "Reorganizar / mover widgets", "Упорядочить / переместить виджеты" };
            d["tip_fit_height"] = new[] { "Ajuster la hauteur au contenu", "Fit height to content", "Höhe an Inhalt anpassen", "Ajustar altura al contenido", "Подогнать высоту по содержимому" };
            d["tip_taskbar_mode"] = new[] { "Mode Barre des tâches", "Taskbar mode", "Taskleisten-Modus", "Modo barra de tareas", "Режим панели задач" };
            d["tip_compact_mode"] = new[] { "Mode Compact / Étendu", "Compact / Expanded mode", "Kompakt- / Erweitert-Modus", "Modo compacto / expandido", "Компактный / расширенный режим" };
            d["tip_lock"] = new[] { "Verrouiller la position et taille", "Lock position and size", "Position und Größe sperren", "Bloquear posición y tamaño", "Закрепить положение и размер" };
            d["tip_pin"] = new[] { "Toujours au premier plan", "Always on top", "Immer im Vordergrund", "Siempre visible", "Поверх всех окон" };
            d["tip_settings"] = new[] { "Modules et paramètres", "Modules & settings", "Module & Einstellungen", "Módulos y ajustes", "Модули и настройки" };
            d["tip_hide"] = new[] { "Réduire dans la barre des tâches", "Minimize to tray", "In Infobereich minimieren", "Minimizar a la bandeja", "Свернуть в трей" };

            // Taskbar controls & tooltips
            d["tip_bar_audio"] = new[] { "Clic: Muet • Molette: Volume", "Click: Mute • Wheel: Volume", "Klick: Stumm • Rad: Lautstärke", "Clic: Silenciar • Rueda: Volumen", "Клик: Без звука • Колесо: Громкость" };
            d["tip_bar_dock"] = new[] { "Position : Gauche / Droite / Scindé (G+D) / Libre", "Position: Left / Right / Split (L+R) / Free", "Position: Links / Rechts / Geteilt (L+R) / Frei", "Posición: Izq. / Der. / Dividido (I+D) / Libre", "Позиция: Лево / Право / Раздельно / Свободно" };
            d["tip_bar_to_widget"] = new[] { "Revenir en mode Widget", "Switch to Widget mode", "Zum Widget-Modus wechseln", "Volver al modo Widget", "Переключить в режим виджета" };
            d["tip_bar_settings"] = new[] { "Paramètres", "Settings", "Einstellungen", "Ajustes", "Настройки" };
            d["tip_bar_hide"] = new[] { "Masquer", "Hide", "Ausblenden", "Ocultar", "Скрыть" };
            d["screen_btn_prefix"] = new[] { "E", "D", "B", "P", "Э" };
            d["tip_bar_screen_fmt"] = new[] { "Changer l'écran ({0}/{1} : {2})", "Switch display ({0}/{1}: {2})", "Bildschirm wechseln ({0}/{1}: {2})", "Cambiar pantalla ({0}/{1}: {2})", "Сменить экран ({0}/{1}: {2})" };
            d["screen_primary_tag"] = new[] { " • Principal", " • Primary", " • Primär", " • Principal", " • Основной" };
            d["screen_label_fmt"] = new[] { "Écran {0}{1} ({2}\u00D7{3})", "Display {0}{1} ({2}\u00D7{3})", "Bildschirm {0}{1} ({2}\u00D7{3})", "Pantalla {0}{1} ({2}\u00D7{3})", "Экран {0}{1} ({2}\u00D7{3})" };
            d["screen_short_fmt"] = new[] { "Écran {0}", "Display {0}", "Bildschirm {0}", "Pantalla {0}", "Экран {0}" };

            // Cards & Telemetry
            d["card_focus_title"] = new[] { "MINUTEUR FOCUS", "FOCUS TIMER", "FOKUS-TIMER", "TEMPORIZADOR FOCUS", "ТАЙМЕР ФОКУСА" };
            d["tip_focus_toggle"] = new[] { "Démarrer / Pause", "Start / Pause", "Start / Pause", "Iniciar / Pausa", "Старт / Пауза" };
            d["tip_focus_reset"] = new[] { "Réinitialiser", "Reset", "Zurücksetzen", "Reiniciar", "Сброс" };
            d["focus_done_title"] = new[] { "PulseDesk — Minuteur Focus", "PulseDesk — Focus Timer", "PulseDesk — Fokus-Timer", "PulseDesk — Temporizador", "PulseDesk — Таймер фокуса" };
            d["focus_done_body"] = new[] { "Session terminée ! Prenez une courte pause.", "Session complete! Take a short break.", "Sitzung beendet! Mach eine kurze Pause.", "¡Sesión terminada! Toma un breve descanso.", "Сессия завершена! Сделайте короткий перерыв." };

            d["weather_loading"] = new[] { "Chargement météo...", "Loading weather...", "Wetter wird geladen...", "Cargando clima...", "Загрузка погоды..." };
            d["weather_offline"] = new[] { "Météo indisponible (hors ligne)", "Weather unavailable (offline)", "Wetter nicht verfügbar (offline)", "Clima no disponible (sin conexión)", "Погода недоступна (офлайн)" };
            d["tip_weather_refresh"] = new[] { "Actualiser la météo", "Refresh weather", "Wetter aktualisieren", "Actualizar clima", "Обновить погоду" };
            d["weather_feels_fmt"] = new[] { "{0} • Ress. {1:0}°", "{0} • Feels {1:0}°", "{0} • Gefühlt {1:0}°", "{0} • Sens. {1:0}°", "{0} • Ощущ. {1:0}°" };
            d["weather_extra_fmt"] = new[] { "Hum {0}% • {1:0} km/h", "Hum {0}% • {1:0} km/h", "Feucht. {0}% • {1:0} km/h", "Hum {0}% • {1:0} km/h", "Влажн. {0}% • {1:0} км/ч" };

            d["periph_header"] = new[] { "BATTERIES PÉRIPHÉRIQUES", "PERIPHERAL BATTERIES", "GERÄTE-AKKUS", "BATERÍAS DE PERIFÉRICOS", "БАТАРЕИ УСТРОЙСТВ" };
            d["tip_periph_refresh"] = new[] { "Actualiser les batteries", "Refresh batteries", "Akkus aktualisieren", "Actualizar baterías", "Обновить батареи" };
            d["periph_searching"] = new[] { "Recherche de périphériques sans fil...", "Scanning wireless devices...", "Suche nach kabellosen Geräten...", "Buscando periféricos inalámbricos...", "Поиск беспроводных устройств..." };
            d["periph_none"] = new[] { "Aucun périphérique détecté", "No device detected", "Kein Gerät erkannt", "Ningún dispositivo detectado", "Устройства не найдены" };
            d["periph_short_lbl"] = new[] { "Périphériques: --", "Devices: --", "Geräte: --", "Dispositivos: --", "Устройства: --" };
            d["bat_min_fmt"] = new[] { "Bat min: {0}%", "Min bat: {0}%", "Min Akku: {0}%", "Bat mín: {0}%", "Мин зар: {0}%" };
            d["low_bat_title_fmt"] = new[] { "Batterie faible — {0}", "Low battery — {0}", "Akku schwach — {0}", "Batería baja — {0}", "Низкий заряд — {0}" };
            d["low_bat_body_fmt"] = new[] { "Niveau restant : {0}%. Pensez à recharger ce périphérique.", "Remaining level: {0}%. Please recharge soon.", "Verbleibend: {0}%. Bitte bald aufladen.", "Nivel restante: {0}%. Recargue este dispositivo.", "Осталось: {0}%. Пора зарядить устройство." };

            d["note_sleep"] = new[] { "En veille", "Idle", "Ruhemodus", "En reposo", "Сон" };
            d["note_charge"] = new[] { "En charge", "Charging", "Lädt", "Cargando", "Зарядка" };
            d["note_off"] = new[] { "Éteint / Hors portée", "Off / Out of range", "Aus / Außer Reichweite", "Apagado / Fuera de alcance", "Выкл. / Вне зоны" };
            d["note_ac"] = new[] { "Secteur", "AC Power", "Netzbetrieb", "Corriente", "От сети" };
            d["name_sys_bat"] = new[] { "Batterie Système", "System Battery", "Systemakku", "Batería del sistema", "Батарея ПК" };
            d["name_bt_dev"] = new[] { "Périphérique Bluetooth", "Bluetooth Device", "Bluetooth-Gerät", "Dispositivo Bluetooth", "Устройство Bluetooth" };
            d["name_logi_dev"] = new[] { "Périphérique Logitech", "Logitech Device", "Logitech-Gerät", "Dispositivo Logitech", "Устройство Logitech" };
            d["disk_default"] = new[] { "Disque", "Drive", "Laufwerk", "Disco", "Диск" };

            d["kind_mouse"] = new[] { "Souris", "Mouse", "Maus", "Ratón", "Мышь" };
            d["kind_keyboard"] = new[] { "Clavier", "Keyboard", "Tastatur", "Teclado", "Клавиатура" };
            d["kind_headset"] = new[] { "Casque", "Headset", "Headset", "Auriculares", "Гарнитура" };
            d["kind_controller"] = new[] { "Manette", "Controller", "Controller", "Mando", "Геймпад" };
            d["kind_sysbat"] = new[] { "Batterie PC", "PC Battery", "PC-Akku", "Batería PC", "Батарея ПК" };

            d["cpu_default"] = new[] { "PROCESSEUR", "PROCESSOR", "PROZESSOR", "PROCESADOR", "ПРОЦЕССОР" };
            d["cpu_temp_tip_cpu"] = new[] { "Température CPU (AMD ADL)", "CPU temperature (AMD ADL)", "CPU-Temperatur (AMD ADL)", "Temperatura CPU (AMD ADL)", "Температура CPU (AMD ADL)" };
            d["cpu_temp_tip_soc"] = new[] { "Température SoC du CPU (AMD ADL)", "CPU SoC temperature (AMD ADL)", "CPU-SoC-Temperatur (AMD ADL)", "Temperatura SoC de CPU (AMD ADL)", "Температура SoC CPU (AMD ADL)" };
            d["cpu_temp_tip_acpi"] = new[] { "Température zone thermique ACPI", "ACPI thermal zone temperature", "ACPI-Wärmezonentemperatur", "Temperatura zona térmica ACPI", "Температура термальной зоны ACPI" };
            d["threads_lbl"] = new[] { "threads", "threads", "Threads", "hilos", "потоков" };
            d["ram_header"] = new[] { "MÉMOIRE VIVE (RAM)", "MEMORY (RAM)", "ARBEITSSPEICHER (RAM)", "MEMORIA RAM", "ОПЕРАТИВНАЯ ПАМЯТЬ" };
            d["gpu_header"] = new[] { "CARTE GRAPHIQUE", "GRAPHICS CARD", "GRAFIKKARTE", "TARJETA GRÁFICA", "ВИДЕОКАРТА" };
            d["gpu_unavail"] = new[] { "Indisponible", "Unavailable", "Nicht verfügbar", "No disponible", "Недоступно" };
            d["gpu_fan_prefix"] = new[] { "Vent.", "Fan", "Lüft.", "Vent.", "Вент." };
            d["gpu_rpm"] = new[] { "RPM", "RPM", "U/min", "RPM", "об/м" };
            d["gpu_high_title"] = new[] { "Température GPU élevée", "High GPU Temperature", "Hohe GPU-Temperatur", "Temperatura GPU alta", "Высокая темп. GPU" };
            d["gpu_high_body_fmt"] = new[] { "Le GPU a atteint {0}°C.", "GPU reached {0}°C.", "GPU erreichte {0}°C.", "La GPU alcanzó {0}°C.", "GPU нагрелся до {0}°C." };

            d["net_header"] = new[] { "RÉSEAU", "NETWORK", "NETZWERK", "RED", "СЕТЬ" };
            d["net_offline_header"] = new[] { "RÉSEAU (HORS LIGNE)", "NETWORK (OFFLINE)", "NETZWERK (OFFLINE)", "RED (SIN CONEXIÓN)", "СЕТЬ (ОФЛАЙН)" };
            d["net_down_lbl"] = new[] { "↓ Réception", "↓ Download", "↓ Download", "↓ Descarga", "↓ Приём" };
            d["net_up_lbl"] = new[] { "↑ Envoi", "↑ Upload", "↑ Upload", "↑ Subida", "↑ Отдача" };
            d["offline_short"] = new[] { "Hors ligne", "Offline", "Offline", "Sin red", "Офлайн" };
            d["net_session_fmt"] = new[] { "Session : ↓ {0}  •  ↑ {1}", "Session: ↓ {0}  •  ↑ {1}", "Sitzung: ↓ {0}  •  ↑ {1}", "Sesión: ↓ {0}  •  ↑ {1}", "Сессия: ↓ {0}  •  ↑ {1}" };

            d["storage_header"] = new[] { "STOCKAGE", "STORAGE", "SPEICHER", "ALMACENAMIENTO", "ДИСКИ" };
            d["drive_free_fmt"] = new[] { "{0:0} {2} libres / {1:0} {2}", "{0:0} {2} free / {1:0} {2}", "{0:0} {2} frei / {1:0} {2}", "{0:0} {2} libres / {1:0} {2}", "{0:0} {2} своб. / {1:0} {2}" };
            d["top_procs_header"] = new[] { "TOP PROCESSUS", "TOP PROCESSES", "TOP-PROZESSE", "PROCESOS PRINCIPALES", "ТОП ПРОЦЕССОВ" };

            d["audio_header"] = new[] { "AUDIO", "AUDIO", "AUDIO", "AUDIO", "АУДИО" };
            d["audio_unavail"] = new[] { "AUDIO INDISPONIBLE", "AUDIO UNAVAILABLE", "AUDIO NICHT VERFÜGBAR", "AUDIO NO DISPONIBLE", "АУДИО НЕДОСТУПНО" };
            d["audio_default_dev"] = new[] { "Audio Windows", "Windows Audio", "Windows Audio", "Audio de Windows", "Аудио Windows" };
            d["tip_media_prev"] = new[] { "Piste précédente", "Previous track", "Vorheriger Titel", "Pista anterior", "Предыдущий трек" };
            d["tip_media_play"] = new[] { "Lecture / Pause", "Play / Pause", "Wiedergabe / Pause", "Reproducir / Pausa", "Воспроизвести / Пауза" };
            d["tip_media_next"] = new[] { "Piste suivante", "Next track", "Nächster Titel", "Pista siguiente", "Следующий трек" };
            d["tip_mute"] = new[] { "Muet / Rétablir", "Mute / Unmute", "Stumm / Ein", "Silenciar / Activar", "Выкл. / Вкл. звук" };

            d["act_sleep_ok"] = new[] { "\u2615 Veille OK", "\u2615 Sleep OK", "\u2615 Ruhez. OK", "\u2615 Reposo OK", "\u2615 Сон ОК" };
            d["act_sleep_keep"] = new[] { "\u2615 Anti-veille", "\u2615 Awake", "\u2615 Wachhalten", "\u2615 Activo", "\u2615 Не спать" };
            d["tip_caffeine"] = new[] { "Empêcher la mise en veille du PC", "Prevent PC sleep", "Standby verhindern", "Evitar suspensión del PC", "Запретить сон ПК" };
            d["act_tasks"] = new[] { "\uD83D\uDCCA Tâches", "\uD83D\uDCCA Tasks", "\uD83D\uDCCA Tasks", "\uD83D\uDCCA Tareas", "\uD83D\uDCCA Задачи" };
            d["tip_tasks"] = new[] { "Ouvrir le Gestionnaire des tâches", "Open Task Manager", "Task-Manager öffnen", "Abrir Administrador de tareas", "Открыть Диспетчер задач" };
            d["act_lock"] = new[] { "\uD83D\uDD12 Verrouiller", "\uD83D\uDD12 Lock PC", "\uD83D\uDD12 Sperren", "\uD83D\uDD12 Bloquear", "\uD83D\uDD12 Блок." };
            d["tip_lock_pc"] = new[] { "Verrouiller la session Windows", "Lock Windows session", "Windows-Sitzung sperren", "Bloquear sesión Windows", "Заблокировать Windows" };
            d["pwr_eco"] = new[] { "Éco", "Eco", "Spar", "Eco", "Эко" };
            d["pwr_bal"] = new[] { "Équilibré", "Balanced", "Ausgew.", "Equilibr.", "Сбаланс." };
            d["pwr_perf"] = new[] { "Perf.", "Perf.", "Leist.", "Rend.", "Макс." };
            d["tip_pwr_eco"] = new[] { "Mode d'alimentation Économie d'énergie", "Power Saver plan", "Energiesparmodus", "Plan Economizador", "Экономия энергии" };
            d["tip_pwr_bal"] = new[] { "Mode d'alimentation Normal", "Balanced power plan", "Ausbalanciert", "Plan Equilibrado", "Сбалансированный" };
            d["tip_pwr_perf"] = new[] { "Mode d'alimentation Haute performance", "High Performance plan", "Höchstleistung", "Plan Alto rendimiento", "Высокая произв." };

            // Units
            d["unit_gb"] = new[] { "Go", "GB", "GB", "GB", "ГБ" };
            d["unit_mb"] = new[] { "Mo", "MB", "MB", "MB", "МБ" };
            d["unit_kb"] = new[] { "Ko", "KB", "KB", "KB", "КБ" };
            d["unit_mbs"] = new[] { "Mo/s", "MB/s", "MB/s", "MB/s", "МБ/с" };
            d["unit_kbs"] = new[] { "Ko/s", "KB/s", "KB/s", "KB/s", "КБ/с" };
            d["unit_mbps"] = new[] { "Mbit/s", "Mbps", "Mbit/s", "Mbps", "Мбит/с" };
            d["unit_kbps"] = new[] { "Kbit/s", "Kbps", "Kbit/s", "Kbps", "Кбит/с" };
            d["up_days_fmt"] = new[] { "{0}j {1}h", "{0}d {1}h", "{0}T {1}h", "{0}d {1}h", "{0}д {1}ч" };
            d["up_hours_fmt"] = new[] { "{0}h {1}m", "{0}h {1}m", "{0}h {1}m", "{0}h {1}m", "{0}ч {1}м" };
            d["up_mins_fmt"] = new[] { "{0}m", "{0}m", "{0}m", "{0}m", "{0}м" };

            // Edit banner & card toolbars
            d["edit_banner"] = new[] { "Glissez les widgets • ✥ pour finir", "Drag widgets • ✥ to finish", "Widgets ziehen • ✥ zum Beenden", "Arrastra widgets • ✥ para terminar", "Перетащите виджеты • ✥ готово" };
            d["tip_card_up"] = new[] { "Monter le widget", "Move widget up", "Widget nach oben", "Subir widget", "Переместить вверх" };
            d["tip_card_down"] = new[] { "Descendre le widget", "Move widget down", "Widget nach unten", "Bajar widget", "Переместить вниз" };
            d["tip_card_size"] = new[] { "Taille du widget : Petit (S) / Normal (M) / Grand (L)", "Widget size: Small (S) / Normal (M) / Large (L)", "Widget-Größe: Klein (S) / Normal (M) / Groß (L)", "Tamaño del widget: Peq. (S) / Normal (M) / Grande (L)", "Размер виджета: Мал. (S) / Норм. (M) / Больш. (L)" };
            d["tip_card_span"] = new[] { "Largeur : 1 colonne ou Pleine largeur", "Width: 1 column or Full width", "Breite: 1 Spalte oder Volle Breite", "Ancho: 1 columna o Ancho completo", "Ширина: 1 колонка или на всю ширину" };
            d["span_wide"] = new[] { "Large", "Wide", "Breit", "Ancho", "Шир." };
            d["span_1col"] = new[] { "1c", "1c", "1c", "1c", "1к" };
            d["span_1col_full"] = new[] { "1 col", "1 col", "1 Sp.", "1 col", "1 кол" };

            // Settings Panel
            d["set_title"] = new[] { "PERSONNALISATION DU WIDGET", "WIDGET CUSTOMIZATION", "WIDGET-ANPASSUNG", "PERSONALIZACIÓN DEL WIDGET", "НАСТРОЙКА ВИДЖЕТА" };
            d["set_done"] = new[] { "Terminer", "Done", "Fertig", "Listo", "Готово" };
            d["set_lang_header"] = new[] { "LANGUE / LANGUAGE", "LANGUAGE", "SPRACHE", "IDIOMA", "ЯЗЫК" };
            d["set_mode_header"] = new[] { "MODE D'AFFICHAGE (RÉGLAGES INDÉPENDANTS)", "DISPLAY MODE (INDEPENDENT SETTINGS)", "ANZEIGEMODUS (EIGENE PROFILE)", "MODO DE PANTALLA (PERFILES INDEPENDIENTES)", "РЕЖИМ ОТОБРАЖЕНИЯ (ОТДЕЛЬНЫЕ ПРОФИЛИ)" };
            d["mode_widget"] = new[] { "Widget", "Widget", "Widget", "Widget", "Виджет" };
            d["mode_compact"] = new[] { "Compact", "Compact", "Kompakt", "Compacto", "Компакт" };
            d["mode_bar"] = new[] { "Sur barre", "Taskbar", "Taskleiste", "En barra", "В панели" };
            d["banner_widget"] = new[] { "Profil actif : Widget étendu (paramètres propres à ce mode)", "Active profile: Expanded Widget (independent settings)", "Aktives Profil: Erweitertes Widget (eigene Einstellungen)", "Perfil activo: Widget extendido (ajustes propios)", "Активный профиль: Расширенный виджет (свои настройки)" };
            d["banner_compact"] = new[] { "Profil actif : Mode Compact (paramètres propres à ce mode)", "Active profile: Compact Mode (independent settings)", "Aktives Profil: Kompakt-Modus (eigene Einstellungen)", "Perfil activo: Modo Compacto (ajustes propios)", "Активный профиль: Компактный режим (свои настройки)" };
            d["banner_bar"] = new[] { "Profil actif : Barre des tâches (paramètres propres à ce mode)", "Active profile: Taskbar Mode (independent settings)", "Aktives Profil: Taskleiste (eigene Einstellungen)", "Perfil activo: Barra de tareas (ajustes propios)", "Активный профиль: Панель задач (свои настройки)" };

            d["set_scale"] = new[] { "Taille globale", "Global size", "Gesamtgröße", "Tamaño global", "Общий размер" };
            d["scale_s"] = new[] { "Petit", "Small", "Klein", "Pequeño", "Мелкий" };
            d["scale_m"] = new[] { "Normal", "Normal", "Normal", "Normal", "Обычный" };
            d["scale_l"] = new[] { "Grand", "Large", "Groß", "Grande", "Крупный" };

            d["set_bar_opts"] = new[] { "OPTIONS SUR LA BARRE DES TÂCHES", "TASKBAR OVERLAY OPTIONS", "TASKLEISTEN-OPTIONEN", "OPCIONES EN BARRA DE TAREAS", "НАСТРОЙКИ ПАНЕЛИ ЗАДАЧ" };
            d["bar_left"] = new[] { "Gauche", "Left", "Links", "Izquierda", "Слева" };
            d["bar_right"] = new[] { "Droite", "Right", "Rechts", "Derecha", "Справа" };
            d["bar_split"] = new[] { "G + D", "L + R", "L + R", "I + D", "Л + П" };
            d["tip_bar_split"] = new[] { "Scinder les infos entre la gauche et la droite", "Split info between left and right", "Infos links und rechts aufteilen", "Dividir información a izquierda y derecha", "Разделить инфо влево и вправо" };
            d["bar_free"] = new[] { "Libre", "Free", "Frei", "Libre", "Своб." };
            d["chk_bar_trans"] = new[] { "Fond transparent (fusionné avec la barre)", "Transparent background (fused with taskbar)", "Transparenter Hintergrund (nahtlos)", "Fondo transparente (integrado)", "Прозрачный фон (слияние с панелью)" };
            d["bar_screen"] = new[] { "Écran cible", "Target display", "Zielbildschirm", "Pantalla destino", "Целевой экран" };

            d["set_presets"] = new[] { "PROFILS RAPIDES", "QUICK PROFILES", "SCHNELLPROFILE", "PERFILES RÁPIDOS", "БЫСТРЫЕ ПРОФИЛИ" };
            d["preset_full"] = new[] { "Complet", "Full", "Voll", "Completo", "Полный" };
            d["preset_gaming"] = new[] { "Gaming HUD", "Gaming HUD", "Gaming HUD", "Gaming HUD", "Игровой HUD" };
            d["preset_minimal"] = new[] { "Minimal", "Minimal", "Minimal", "Minimal", "Минимум" };

            d["set_cols_header"] = new[] { "COLONNES (WIDGET)", "COLUMNS (WIDGET)", "SPALTEN (WIDGET)", "COLUMNAS (WIDGET)", "КОЛОНКИ (ВИДЖЕТ)" };
            d["set_cols_lbl"] = new[] { "Colonnes", "Columns", "Spalten", "Columnas", "Колонки" };
            d["col_auto"] = new[] { "Auto", "Auto", "Auto", "Auto", "Авто" };

            d["order_header_widget"] = new[] { "ORDRE & TAILLE DES WIDGETS", "WIDGET ORDER & SIZE", "WIDGET-REIHENFOLGE & GRÖSSE", "ORDEN Y TAMAÑO DE WIDGETS", "ПОРЯДОК И РАЗМЕР ВИДЖЕТОВ" };
            d["order_header_bar"] = new[] { "ORDRE SUR LA BARRE DES TÂCHES", "TASKBAR MODULE ORDER", "TASKLEISTEN-REIHENFOLGE", "ORDEN EN BARRA DE TAREAS", "ПОРЯДОК НА ПАНЕЛИ ЗАДАЧ" };
            d["order_header_split"] = new[] { "ORDRE & CÔTÉ (GAUCHE / DROITE)", "ORDER & SIDE (LEFT / RIGHT)", "REIHENFOLGE & SEITE (L / R)", "ORDEN Y LADO (IZQ. / DER.)", "ПОРЯДОК И СТОРОНА (ЛЕВО / ПРАВО)" };
            d["btn_reset"] = new[] { "Réinitialiser", "Reset", "Zurücksetzen", "Restablecer", "Сбросить" };
            d["tip_up"] = new[] { "Monter", "Move up", "Hoch", "Subir", "Вверх" };
            d["tip_down"] = new[] { "Descendre", "Move down", "Runter", "Bajar", "Вниз" };
            d["tip_side"] = new[] { "Changer de côté (Gauche / Droite)", "Switch side (Left / Right)", "Seite wechseln (Links / Rechts)", "Cambiar lado (Izq. / Der.)", "Сменить сторону (Лево / Право)" };

            d["set_modules"] = new[] { "MODULES VISIBLES", "VISIBLE MODULES", "SICHTBARE MODULE", "MÓDULOS VISIBLES", "ВИДИМЫЕ МОДУЛИ" };
            d["chk_clock"] = new[] { "Horloge & Date", "Clock & Date", "Uhr & Datum", "Reloj y Fecha", "Часы и дата" };
            d["chk_seconds"] = new[] { "Afficher les secondes", "Show seconds", "Sekunden anzeigen", "Mostrar segundos", "Показывать секунды" };
            d["chk_uptime"] = new[] { "Temps d'activité (Uptime)", "System Uptime", "Betriebszeit (Uptime)", "Tiempo activo (Uptime)", "Время работы (Uptime)" };
            d["chk_focus"] = new[] { "Minuteur Focus / Pomodoro", "Focus Timer / Pomodoro", "Fokus-Timer / Pomodoro", "Temporizador Focus / Pomodoro", "Таймер фокуса / Помодоро" };
            d["chk_weather"] = new[] { "Météo locale", "Local weather", "Lokales Wetter", "Clima local", "Местная погода" };
            d["chk_periph"] = new[] { "Batteries Périphériques (Souris/Clavier/Casque)", "Peripheral Batteries (Mouse/Keyboard/Headset)", "Geräte-Akkus (Maus/Tastatur/Headset)", "Baterías (Ratón/Teclado/Auriculares)", "Батареи (Мышь/Клавиатура/Гарнитура)" };
            d["chk_hidedisc"] = new[] { "Masquer périphériques éteints", "Hide offline peripherals", "Getrennte Geräte ausblenden", "Ocultar dispositivos apagados", "Скрывать отключённые устройства" };
            d["chk_lowbat"] = new[] { "Alerte batterie faible", "Low battery alert", "Akku-Warnung", "Alerta de batería baja", "Уведомление о низком заряде" };
            d["chk_cpu"] = new[] { "Processeur (CPU + Fréquence + Graphe)", "Processor (CPU + Clock + Graph)", "Prozessor (CPU + Takt + Graph)", "Procesador (CPU + Frecuencia + Gráfico)", "Процессор (CPU + Частота + График)" };
            d["chk_ram"] = new[] { "Mémoire Vive (RAM + Graphe)", "Memory (RAM + Graph)", "Arbeitsspeicher (RAM + Graph)", "Memoria RAM (+ Gráfico)", "Оперативная память (RAM + График)" };
            d["chk_gpu"] = new[] { "Carte Graphique (GPU + Temp + VRAM)", "Graphics Card (GPU + Temp + VRAM)", "Grafikkarte (GPU + Temp + VRAM)", "Tarjeta Gráfica (GPU + Temp + VRAM)", "Видеокарта (GPU + Темп. + VRAM)" };
            d["chk_highgpu"] = new[] { "Alerte GPU chaud (> 88°C)", "High GPU temp alert (> 88°C)", "GPU-Überhitzungswarnung (> 88°C)", "Alerta GPU caliente (> 88°C)", "Предупреждение о нагреве GPU (> 88°C)" };
            d["chk_net"] = new[] { "Réseau (Débit ↓/↑ + Graphe)", "Network (Speed ↓/↑ + Graph)", "Netzwerk (Rate ↓/↑ + Graph)", "Red (Velocidad ↓/↑ + Gráfico)", "Сеть (Скорость ↓/↑ + График)" };
            d["chk_netbits"] = new[] { "Débit réseau en Mbit/s (comme Windows)", "Network speed in Mbps (like Windows)", "Netzwerkrate in Mbit/s (wie Windows)", "Velocidad en Mbps (como Windows)", "Скорость в Мбит/с (как в Windows)" };
            d["chk_netsess"] = new[] { "Cumul trafic de la session", "Session data total", "Sitzungs-Datenverbrauch", "Tráfico acumulado de sesión", "Трафик за текущую сессию" };
            d["chk_ping"] = new[] { "Latence Ping (1.1.1.1)", "Ping latency (1.1.1.1)", "Ping-Latenz (1.1.1.1)", "Latencia Ping (1.1.1.1)", "Пинг-задержка (1.1.1.1)" };
            d["chk_storage"] = new[] { "Disques / Stockage", "Drives / Storage", "Laufwerke / Speicher", "Discos / Almacenamiento", "Диски / Хранилище" };
            d["chk_topprocs"] = new[] { "Top 3 Processus actifs", "Top 3 active processes", "Top 3 aktive Prozesse", "Top 3 procesos activos", "Топ-3 активных процесса" };
            d["chk_audio"] = new[] { "Contrôle Audio & Média", "Audio & Media controls", "Audio- & Mediensteuerung", "Control de Audio y Media", "Управление звуком и медиа" };
            d["chk_actions"] = new[] { "Actions Rapides & Alimentation", "Quick Actions & Power Plan", "Schnellaktionen & Energieplan", "Acciones rápidas y Energía", "Быстрые действия и Питание" };

            d["set_perf"] = new[] { "PERFORMANCE & CONFORT", "PERFORMANCE & BEHAVIOR", "LEISTUNG & KOMFORT", "RENDIMIENTO Y CONFORT", "ПРОИЗВОДИТЕЛЬНОСТЬ И УДОБСТВО" };
            d["set_refresh"] = new[] { "Rafraîch.", "Refresh", "Intervall", "Refresco", "Обновл." };
            d["chk_hotkey"] = new[] { "Raccourci Alt+P (Afficher / Masquer)", "Hotkey Alt+P (Show / Hide)", "Hotkey Alt+P (Zeigen / Verstecken)", "Atajo Alt+P (Mostrar / Ocultar)", "Клавиши Alt+P (Показать / Скрыть)" };
            d["chk_hidefs"] = new[] { "Masquer auto en jeu / plein écran", "Auto-hide in fullscreen / games", "In Vollbild / Spielen ausblenden", "Ocultar en pantalla completa", "Скрывать в играх / полном экране" };
            d["chk_ghost"] = new[] { "Mode Fantôme / Clic à travers (Ctrl+Alt+P)", "Ghost mode / Click-through (Ctrl+Alt+P)", "Geistermodus / Durchklickbar (Ctrl+Alt+P)", "Modo Fantasma / Clic a través (Ctrl+Alt+P)", "Прозрачный клик (Ctrl+Alt+P)" };

            d["set_city"] = new[] { "VILLE MÉTÉO (OPEN-METEO)", "WEATHER CITY (OPEN-METEO)", "WETTER-STADT (OPEN-METEO)", "CIUDAD DEL CLIMA (OPEN-METEO)", "ГОРОД ПОГОДЫ (OPEN-METEO)" };
            d["btn_search"] = new[] { "Chercher", "Search", "Suchen", "Buscar", "Найти" };

            d["set_appearance"] = new[] { "APPARENCE & COMPORTEMENT", "APPEARANCE & BEHAVIOR", "DARSTELLUNG & VERHALTEN", "APARIENCIA Y COMPORTAMIENTO", "ВНЕШНИЙ ВИД И ПОВЕДЕНИЕ" };
            d["set_opacity"] = new[] { "Opacité", "Opacity", "Deckkraft", "Opacidad", "Прозрачн." };
            d["set_theme"] = new[] { "Thème", "Accent", "Akzent", "Tema", "Акцент" };
            d["theme_cyan"] = new[] { "Cyan", "Cyan", "Cyan", "Cian", "Голубой" };
            d["theme_emerald"] = new[] { "Émeraude", "Emerald", "Smaragd", "Esmeralda", "Изумрудный" };
            d["theme_violet"] = new[] { "Violet", "Violet", "Violett", "Violeta", "Фиолетовый" };
            d["theme_amber"] = new[] { "Ambre", "Amber", "Bernstein", "Ámbar", "Янтарный" };
            d["theme_rose"] = new[] { "Corail", "Rose", "Koralle", "Coral", "Коралловый" };
            d["chk_topmost"] = new[] { "Toujours au premier plan", "Always on top", "Immer im Vordergrund", "Siempre encima", "Поверх всех окон" };
            d["chk_lockpos"] = new[] { "Verrouiller la position et taille", "Lock position & size", "Position & Größe sperren", "Bloquear posición y tamaño", "Закрепить положение и размер" };
            d["chk_autostart"] = new[] { "Lancer au démarrage de Windows", "Start with Windows", "Mit Windows starten", "Iniciar con Windows", "Запускать с Windows" };
            d["btn_recenter"] = new[] { "Recentrer", "Recenter", "Zentrieren", "Centrar", "По центру" };
            d["btn_quit"] = new[] { "Quitter PulseDesk", "Quit PulseDesk", "PulseDesk beenden", "Salir de PulseDesk", "Выйти из PulseDesk" };

            // Module friendly names (order list)
            d["mod_clock"] = new[] { "Horloge & Date", "Clock & Date", "Uhr & Datum", "Reloj y Fecha", "Часы и дата" };
            d["mod_clock_short"] = new[] { "Horloge", "Clock", "Uhr", "Reloj", "Часы" };
            d["mod_focus"] = new[] { "Minuteur Focus", "Focus Timer", "Fokus-Timer", "Temporizador", "Таймер фокуса" };
            d["mod_weather"] = new[] { "Météo", "Weather", "Wetter", "Clima", "Погода" };
            d["mod_peripherals"] = new[] { "Batteries", "Batteries", "Akkus", "Baterías", "Батареи" };
            d["mod_cpu"] = new[] { "CPU", "CPU", "CPU", "CPU", "CPU" };
            d["mod_ram"] = new[] { "RAM", "RAM", "RAM", "RAM", "RAM" };
            d["mod_gpu"] = new[] { "GPU", "GPU", "GPU", "GPU", "GPU" };
            d["mod_network"] = new[] { "Réseau", "Network", "Netzwerk", "Red", "Сеть" };
            d["mod_storage"] = new[] { "Disques / Stockage", "Drives / Storage", "Laufwerke", "Almacenamiento", "Диски" };
            d["mod_topprocs"] = new[] { "Top Processus", "Top Processes", "Top-Prozesse", "Top Procesos", "Топ процессов" };
            d["mod_audio"] = new[] { "Audio", "Audio", "Audio", "Audio", "Аудио" };
            d["mod_actions"] = new[] { "Actions Rapides", "Quick Actions", "Schnellaktionen", "Acciones rápidas", "Действия" };

            // Tray icon & context menu
            d["tray_tooltip"] = new[] { "PulseDesk — Widget & Barre PC", "PulseDesk — PC Widget & Bar", "PulseDesk — PC-Widget & Leiste", "PulseDesk — Widget y Barra PC", "PulseDesk — Виджет и панель ПК" };
            d["tray_toggle"] = new[] { "Afficher / Masquer (Alt+P)", "Show / Hide (Alt+P)", "Zeigen / Verstecken (Alt+P)", "Mostrar / Ocultar (Alt+P)", "Показать / Скрыть (Alt+P)" };
            d["tray_mode_widget"] = new[] { "Mode Widget", "Widget Mode", "Widget-Modus", "Modo Widget", "Режим виджета" };
            d["tray_mode_compact"] = new[] { "Mode Compact", "Compact Mode", "Kompakt-Modus", "Modo Compacto", "Компактный режим" };
            d["tray_mode_bar"] = new[] { "Mode Barre des tâches", "Taskbar Mode", "Taskleisten-Modus", "Modo Barra de tareas", "Режим панели задач" };
            d["tray_mode_split"] = new[] { "Barre scindée (Gauche + Droite)", "Split Bar (Left + Right)", "Geteilte Leiste (Links + Rechts)", "Barra dividida (Izq. + Der.)", "Раздельная панель (Лево + Право)" };
            d["tray_screen"] = new[] { "Écran barre des tâches", "Taskbar display", "Taskleisten-Bildschirm", "Pantalla de la barra", "Экран панели задач" };
            d["tray_lang"] = new[] { "Langue / Language", "Language", "Sprache", "Idioma", "Язык" };
            d["tray_ghost"] = new[] { "Mode Fantôme (Clic à travers)", "Ghost Mode (Click-through)", "Geistermodus (Durchklickbar)", "Modo Fantasma (Clic a través)", "Прозрачный клик" };
            d["tray_reorder"] = new[] { "Réorganiser les widgets", "Rearrange widgets", "Widgets anordnen", "Reorganizar widgets", "Упорядочить виджеты" };
            d["tray_refresh_bat"] = new[] { "Actualiser les batteries", "Refresh batteries", "Akkus aktualisieren", "Actualizar baterías", "Обновить батареи" };
            d["tray_settings"] = new[] { "Paramètres", "Settings", "Einstellungen", "Ajustes", "Настройки" };
            d["tray_quit"] = new[] { "Quitter PulseDesk", "Quit PulseDesk", "PulseDesk beenden", "Salir de PulseDesk", "Выйти из PulseDesk" };

            // Weather WMO descriptions
            d["wmo_sun"] = new[] { "Ensoleillé", "Sunny", "Sonnig", "Soleado", "Ясно" };
            d["wmo_clear_night"] = new[] { "Nuit claire", "Clear night", "Klare Nacht", "Noche despejada", "Ясная ночь" };
            d["wmo_partly_day"] = new[] { "Peu nuageux", "Mostly clear", "Leicht bewölkt", "Poco nuboso", "Малооблачно" };
            d["wmo_partly_night"] = new[] { "Nuit dégagée", "Mostly clear night", "Meist klar", "Noche poco nubosa", "Малооблачная ночь" };
            d["wmo_partly_cloudy"] = new[] { "Partiellement nuageux", "Partly cloudy", "Teilweise bewölkt", "Parcialmente nublado", "Переменная облачность" };
            d["wmo_overcast"] = new[] { "Couvert", "Overcast", "Bedeckt", "Nublado", "Пасмурно" };
            d["wmo_fog"] = new[] { "Brouillard", "Fog", "Nebel", "Niebla", "Туман" };
            d["wmo_drizzle"] = new[] { "Bruine", "Drizzle", "Nieselregen", "Llovizna", "Морось" };
            d["wmo_rain"] = new[] { "Pluie", "Rain", "Regen", "Lluvia", "Дождь" };
            d["wmo_snow"] = new[] { "Neige", "Snow", "Schnee", "Nieve", "Снег" };
            d["wmo_storm"] = new[] { "Orage", "Thunderstorm", "Gewitter", "Tormenta", "Гроза" };
            d["wmo_variable"] = new[] { "Variable", "Variable", "Wechselhaft", "Variable", "Переменно" };

            return d;
        }
    }
}
