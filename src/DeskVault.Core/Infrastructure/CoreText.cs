using System.Globalization;

namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Localized strings produced by the Core layer (default category names, preset rule names,
/// archive sub-folder names, history messages and the dock's weather words) in the ten interface languages.
/// The WPF layer keeps its own ResourceDictionaries and switches this table together with them.
/// </summary>
public static class CoreText
{
    public const string TraditionalChinese = "zh-TW";
    public const string SimplifiedChinese = "zh-CN";
    public const string English = "en";
    public const string Japanese = "ja";
    public const string Korean = "ko";
    public const string German = "de";
    public const string Russian = "ru";
    public const string Spanish = "es";
    public const string BrazilianPortuguese = "pt-BR";
    public const string French = "fr";

    /// <summary>The ten interface languages, in the order of every translation row below.</summary>
    public static readonly IReadOnlyList<string> SupportedLanguages = new[]
    {
        TraditionalChinese, SimplifiedChinese, English, Japanese, Korean, German, Russian, Spanish, BrazilianPortuguese, French,
    };

    private static string _language = TraditionalChinese;

    public static string Language
    {
        get => _language;
        set => _language = Normalize(value);
    }

    /// <summary>
    /// Maps an OS culture name to an interface language: zh-Hans / CN / SG → Simplified Chinese, other Chinese →
    /// Traditional Chinese, ja / ko / de / ru / es / fr by their language part, any Portuguese → Brazilian Portuguese,
    /// everything else → English.
    /// </summary>
    public static string DetectFromCulture(string cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName)) return English;
        var c = cultureName.Trim().Replace('_', '-');
        var primary = c.Split('-')[0].ToLowerInvariant();
        switch (primary)
        {
            case "zh":
                if (c.Contains("Hans", StringComparison.OrdinalIgnoreCase)
                    || c.EndsWith("CN", StringComparison.OrdinalIgnoreCase)
                    || c.EndsWith("SG", StringComparison.OrdinalIgnoreCase))
                    return SimplifiedChinese;
                return TraditionalChinese;
            case "ja": return Japanese;
            case "ko": return Korean;
            case "de": return German;
            case "ru": return Russian;
            case "es": return Spanish;
            case "pt": return BrazilianPortuguese;
            case "fr": return French;
            default: return English;
        }
    }

    public static string DetectFromCurrentCulture() => DetectFromCulture(CultureInfo.CurrentUICulture.Name);

    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return TraditionalChinese;
        foreach (var l in SupportedLanguages)
            if (string.Equals(l, language.Trim(), StringComparison.OrdinalIgnoreCase)) return l;
        return DetectFromCulture(language);
    }

    /// <summary>The supported language spelled exactly like <paramref name="language"/> (any case), or null.</summary>
    public static string? Supported(string? language) =>
        SupportedLanguages.FirstOrDefault(l => string.Equals(l, language?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static string Get(string key) => Get(key, _language);

    public static string Get(string key, string language)
    {
        if (!Table.TryGetValue(key, out var row)) return key;
        var index = IndexOf(Normalize(language));
        return row[index];
    }

    public static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>All translations of a key; used to recognise default names regardless of the active language.</summary>
    public static IEnumerable<string> AllTranslations(string key) =>
        Table.TryGetValue(key, out var row) ? row.Distinct(StringComparer.Ordinal) : Enumerable.Empty<string>();

    /// <summary>Every key of the table (the audits check that each one has ten non-empty translations).</summary>
    public static IEnumerable<string> Keys => Table.Keys;

    private static int IndexOf(string language)
    {
        for (var i = 0; i < SupportedLanguages.Count; i++)
            if (SupportedLanguages[i] == language) return i;
        return 0;
    }

    /// <summary>One row: zh-TW, zh-CN, en, ja, ko, de, ru, es, pt-BR, fr.</summary>
    private static string[] T(string tw, string cn, string en, string ja, string ko, string de, string ru, string es, string pt, string fr) =>
        new[] { tw, cn, en, ja, ko, de, ru, es, pt, fr };

    private static readonly Dictionary<string, string[]> Table = new()
    {
        ["Cat.Remote"] = T("遠端 & 網管", "远程 & 网管", "Remote & Network", "リモート & ネットワーク", "원격 & 네트워크",
            "Remote & Netzwerk", "Удалённый доступ и сеть", "Remoto y redes", "Remoto e redes", "Accès distant et réseau"),
        ["Cat.Hardware"] = T("硬體 & 系統工具", "硬件 & 系统工具", "Hardware & System", "ハードウェア & システム", "하드웨어 & 시스템",
            "Hardware & System", "Оборудование и система", "Hardware y sistema", "Hardware e sistema", "Matériel et système"),
        ["Cat.Dev"] = T("開發 & 設計", "开发 & 设计", "Dev & Design", "開発 & デザイン", "개발 & 디자인",
            "Entwicklung & Design", "Разработка и дизайн", "Desarrollo y diseño", "Desenvolvimento e design", "Développement et design"),
        ["Cat.Daily"] = T("日常 & 通訊", "日常 & 通讯", "Daily & Chat", "日常 & チャット", "일상 & 메신저",
            "Alltag & Chat", "Повседневное и общение", "Día a día y chat", "Dia a dia e chat", "Quotidien et messagerie"),
        ["Cat.Inbox"] = T("暫存收件匣", "暂存收件箱", "Inbox", "受信トレイ", "임시 보관함",
            "Eingang", "Входящие", "Bandeja de entrada", "Caixa de entrada", "Boîte de réception"),
        ["Cat.Common"] = T("常用", "常用", "Favorites", "よく使う項目", "자주 사용",
            "Favoriten", "Избранное", "Favoritos", "Favoritos", "Favoris"),

        ["Virtual.RecycleBin"] = T("資源回收筒", "回收站", "Recycle Bin", "ごみ箱", "휴지통",
            "Papierkorb", "Корзина", "Papelera de reciclaje", "Lixeira", "Corbeille"),
        ["Virtual.ThisPc"] = T("此電腦", "此电脑", "This PC", "PC", "내 PC",
            "Dieser PC", "Этот компьютер", "Este equipo", "Este Computador", "Ce PC"),

        ["Box.Default"] = T("桌面收納盒", "桌面收纳盒", "Desktop Shelf", "デスクトップ ボックス", "바탕 화면 보관함",
            "Desktop-Ablage", "Полка рабочего стола", "Estante del escritorio", "Estante da área de trabalho", "Étagère du bureau"),
        ["Box.New"] = T("新收納盒", "新收纳盒", "New Shelf", "新しいボックス", "새 보관함",
            "Neue Ablage", "Новая полка", "Nuevo estante", "Nova estante", "Nouvelle étagère"),
        ["Tab.New"] = T("新分頁", "新分页", "New Tab", "新しいタブ", "새 탭",
            "Neuer Tab", "Новая вкладка", "Nueva pestaña", "Nova aba", "Nouvel onglet"),
        ["Note.Default"] = T("待辦與續費", "待办与续费", "To-dos & Renewals", "ToDo と更新期限", "할 일 & 갱신",
            "Aufgaben & Verlängerungen", "Дела и продления", "Tareas y renovaciones", "Tarefas e renovações", "Tâches et renouvellements"),
        ["Note.New"] = T("新便箋", "新便笺", "New Note", "新しい付箋", "새 메모",
            "Neue Notiz", "Новая заметка", "Nueva nota", "Nova nota", "Nouvelle note"),

        ["Rule.Images"] = T("截圖與圖片", "截图与图片", "Screenshots & Images", "スクリーンショットと画像", "스크린샷 및 이미지",
            "Screenshots & Bilder", "Скриншоты и изображения", "Capturas e imágenes", "Capturas e imagens", "Captures et images"),
        ["Rule.Docs"] = T("文件與表格", "文档与表格", "Documents & Sheets", "ドキュメントと表", "문서 및 스프레드시트",
            "Dokumente & Tabellen", "Документы и таблицы", "Documentos y hojas de cálculo", "Documentos e planilhas", "Documents et tableurs"),
        ["Rule.Engineering"] = T("工程、韌體與壓縮包", "工程、固件与压缩包", "Engineering, Firmware & Archives", "エンジニアリング・ファームウェア・アーカイブ", "엔지니어링, 펌웨어 및 압축 파일",
            "Technik, Firmware & Archive", "Инженерные файлы, прошивки и архивы", "Ingeniería, firmware y comprimidos", "Engenharia, firmware e compactados", "Ingénierie, firmware et archives"),
        ["Rule.OldFolders"] = T("過期桌面資料夾", "过期桌面文件夹", "Stale Desktop Folders", "古いデスクトップ フォルダー", "오래된 바탕 화면 폴더",
            "Alte Desktop-Ordner", "Старые папки рабочего стола", "Carpetas antiguas del escritorio", "Pastas antigas da área de trabalho", "Anciens dossiers du bureau"),
        ["Rule.Installers"] = T("Downloads 過期安裝包", "Downloads 过期安装包", "Old Installers in Downloads", "ダウンロード内の古いインストーラー", "다운로드의 오래된 설치 파일",
            "Alte Installer in Downloads", "Старые установщики в «Загрузках»", "Instaladores antiguos en Descargas", "Instaladores antigos em Downloads", "Anciens installeurs dans Téléchargements"),
        ["Rule.New"] = T("新規則", "新规则", "New Rule", "新しいルール", "새 규칙",
            "Neue Regel", "Новое правило", "Nueva regla", "Nova regra", "Nouvelle règle"),

        ["Folder.Images"] = T("圖片截圖", "图片截图", "Images", "画像", "이미지",
            "Bilder", "Изображения", "Imágenes", "Imagens", "Images"),
        ["Folder.Docs"] = T("文件", "文档", "Documents", "ドキュメント", "문서",
            "Dokumente", "Документы", "Documentos", "Documentos", "Documents"),
        ["Folder.Engineering"] = T("工程與壓縮包", "工程与压缩包", "Engineering", "エンジニアリング", "엔지니어링",
            "Technik", "Инженерия", "Ingeniería", "Engenharia", "Ingénierie"),
        ["Folder.OldFolders"] = T("舊資料夾", "旧文件夹", "Old Folders", "古いフォルダー", "오래된 폴더",
            "Alte Ordner", "Старые папки", "Carpetas antiguas", "Pastas antigas", "Anciens dossiers"),
        ["Ext.Other"] = T("其他", "其他", "Other", "その他", "기타",
            "Sonstige", "Другое", "Otros", "Outros", "Autres"),
        ["Folder.Large"] = T("大檔案", "大文件", "Large Files", "大きなファイル", "큰 파일",
            "Große Dateien", "Большие файлы", "Archivos grandes", "Arquivos grandes", "Fichiers volumineux"),

        ["Msg.Locked"] = T("檔案使用中，已延後處理", "文件使用中，已延后处理", "File is in use; postponed", "ファイルが使用中のため後回しにしました", "파일이 사용 중이라 나중에 처리합니다",
            "Datei wird verwendet, zurückgestellt", "Файл используется, отложено", "El archivo está en uso; se pospuso", "O arquivo está em uso; adiado", "Fichier en cours d’utilisation, reporté"),
        ["Msg.NotFound"] = T("來源已不存在", "来源已不存在", "Source no longer exists", "元のファイルがありません", "원본이 더 이상 없습니다",
            "Quelle existiert nicht mehr", "Источник больше не существует", "El origen ya no existe", "A origem não existe mais", "La source n’existe plus"),
        ["Msg.AccessDenied"] = T("權限不足", "权限不足", "Access denied", "アクセスが拒否されました", "액세스가 거부되었습니다",
            "Zugriff verweigert", "Доступ запрещён", "Acceso denegado", "Acesso negado", "Accès refusé"),
        ["Msg.RecycleFailed"] = T("無法送進資源回收桶", "无法送进回收站", "Could not send to the Recycle Bin", "ごみ箱に移動できませんでした", "휴지통으로 보낼 수 없습니다",
            "Nicht in den Papierkorb verschoben", "Не удалось переместить в корзину", "No se pudo enviar a la papelera", "Não foi possível enviar para a Lixeira", "Impossible de mettre à la corbeille"),
        ["Msg.RestoreFromBin"] = T("請從資源回收桶手動還原", "请从回收站手动还原", "Restore it manually from the Recycle Bin", "ごみ箱から手動で元に戻してください", "휴지통에서 직접 복원하세요",
            "Bitte manuell aus dem Papierkorb wiederherstellen", "Восстановите вручную из корзины", "Restáuralo manualmente desde la papelera", "Restaure manualmente pela Lixeira", "Restaurez-le manuellement depuis la corbeille"),
        ["Msg.DestMissing"] = T("目標檔案已不存在，無法復原", "目标文件已不存在，无法撤销", "The moved file no longer exists", "移動したファイルがないため元に戻せません", "이동한 파일이 없어 되돌릴 수 없습니다",
            "Die verschobene Datei existiert nicht mehr", "Перемещённый файл больше не существует", "El archivo movido ya no existe", "O arquivo movido não existe mais", "Le fichier déplacé n’existe plus"),
        ["Msg.BoxLinkFailed"] = T("無法加入收納盒", "无法加入收纳盒", "Could not add to the shelf", "ボックスに追加できませんでした", "보관함에 추가할 수 없습니다",
            "Nicht zur Ablage hinzugefügt", "Не удалось добавить на полку", "No se pudo añadir al estante", "Não foi possível adicionar à estante", "Impossible d’ajouter à l’étagère"),
        ["Msg.SizeMismatch"] = T("複製後大小校驗失敗", "复制后大小校验失败", "Size verification failed after copy", "コピー後のサイズ確認に失敗しました", "복사 후 크기 확인에 실패했습니다",
            "Größenprüfung nach dem Kopieren fehlgeschlagen", "Размер после копирования не совпал", "Falló la comprobación del tamaño tras copiar", "Falha na verificação do tamanho após a cópia", "Échec du contrôle de taille après la copie"),
        ["Msg.Error"] = T("處理失敗：{0}", "处理失败：{0}", "Failed: {0}", "失敗しました: {0}", "실패: {0}",
            "Fehlgeschlagen: {0}", "Ошибка: {0}", "Error: {0}", "Falha: {0}", "Échec : {0}"),
        ["Msg.UnsafeArgs"] = T("檔名含有 % ! ^ 等批次檔特殊字元，為安全起見未傳給此工具", "文件名含有 % ! ^ 等批处理特殊字符，为安全起见未传给此工具",
            "File names containing batch special characters (% ! ^) are not passed to this tool for safety",
            "バッチの特殊文字（% ! ^）を含むファイル名は、安全のためこのツールに渡しません",
            "배치 특수 문자(% ! ^)가 포함된 파일 이름은 안전을 위해 이 도구에 전달하지 않습니다",
            "Dateinamen mit Batch-Sonderzeichen (% ! ^) werden aus Sicherheitsgründen nicht an dieses Tool übergeben",
            "Имена файлов со спецсимволами пакетных файлов (% ! ^) из соображений безопасности не передаются этому инструменту",
            "Por seguridad, los nombres con caracteres especiales de lotes (% ! ^) no se pasan a esta herramienta",
            "Por segurança, nomes com caracteres especiais de lote (% ! ^) não são passados para esta ferramenta",
            "Par sécurité, les noms contenant des caractères spéciaux de lot (% ! ^) ne sont pas transmis à cet outil"),
        ["Suffix.Restored"] = T("復原", "撤销", "restored", "復元", "복원됨",
            "wiederhergestellt", "восстановлено", "restaurado", "restaurado", "restauré"),

        ["Batch.ManualTidy"] = T("手動大掃除（{0} 個項目）", "手动大扫除（{0} 个项目）", "Manual clean-up ({0} items)", "手動で整理（{0} 件）", "수동 정리({0}개 항목)",
            "Manuell aufgeräumt ({0} Elemente)", "Ручная уборка (элементов: {0})", "Limpieza manual ({0} elementos)", "Limpeza manual ({0} itens)", "Rangement manuel ({0} éléments)"),
        ["Batch.AutoTidy"] = T("自動歸檔（{0} 個項目）", "自动归档（{0} 个项目）", "Auto archive ({0} items)", "自動アーカイブ（{0} 件）", "자동 보관({0}개 항목)",
            "Automatisch archiviert ({0} Elemente)", "Автоархивация (элементов: {0})", "Archivado automático ({0} elementos)", "Arquivamento automático ({0} itens)", "Archivage auto ({0} éléments)"),
        ["Batch.DragMove"] = T("拖放搬移到 {0}", "拖放移动到 {0}", "Dragged into {0}", "{0} にドラッグで移動", "{0}(으)로 끌어서 이동",
            "Nach {0} verschoben", "Перемещено в {0}", "Arrastrado a {0}", "Arrastado para {0}", "Déplacé vers {0}"),
        ["Batch.DragCopy"] = T("拖放複製到 {0}", "拖放复制到 {0}", "Copied into {0}", "{0} にドラッグでコピー", "{0}(으)로 끌어서 복사",
            "Nach {0} kopiert", "Скопировано в {0}", "Copiado a {0}", "Copiado para {0}", "Copié vers {0}"),
        ["Batch.Duplicates"] = T("重複檔清理（{0} 個檔案）", "重复文件清理（{0} 个文件）", "Duplicate clean-up ({0} files)", "重複ファイルの整理（{0} 件）", "중복 파일 정리({0}개 파일)",
            "Duplikate bereinigt ({0} Dateien)", "Очистка дубликатов (файлов: {0})", "Limpieza de duplicados ({0} archivos)", "Limpeza de duplicados ({0} arquivos)", "Nettoyage des doublons ({0} fichiers)"),
        ["Batch.RadarRecycle"] = T("大檔雷達：送進資源回收桶", "大文件雷达：送进回收站", "Large file radar: recycled", "大容量ファイル レーダー: ごみ箱へ", "대용량 파일 레이더: 휴지통으로",
            "Große-Dateien-Radar: Papierkorb", "Радар больших файлов: в корзину", "Radar de archivos grandes: a la papelera", "Radar de arquivos grandes: para a Lixeira", "Radar des gros fichiers : corbeille"),
        ["Batch.RadarArchive"] = T("大檔雷達：移至歸檔", "大文件雷达：移至归档", "Large file radar: archived", "大容量ファイル レーダー: アーカイブへ", "대용량 파일 레이더: 보관 폴더로",
            "Große-Dateien-Radar: archiviert", "Радар больших файлов: в архив", "Radar de archivos grandes: archivados", "Radar de arquivos grandes: arquivados", "Radar des gros fichiers : archivés"),
        ["Batch.ShelfRecycle"] = T("收納盒：送進資源回收桶", "收纳盒：送进回收站", "Shelf: recycled", "ボックス: ごみ箱へ", "보관함: 휴지통으로",
            "Ablage: Papierkorb", "Полка: в корзину", "Estante: a la papelera", "Estante: para a Lixeira", "Étagère : corbeille"),

        // Dock weather (WMO weather codes, see WeatherModel.KindOf): short words that fit under the tile's picture.
        ["Weather.Clear"] = T("晴", "晴", "Clear", "晴れ", "맑음", "Klar", "Ясно", "Despejado", "Céu limpo", "Dégagé"),
        ["Weather.ClearNight"] = T("晴夜", "晴夜", "Clear night", "晴れた夜", "맑은 밤", "Klare Nacht", "Ясная ночь", "Noche clara", "Noite limpa", "Nuit claire"),
        ["Weather.PartlyCloudy"] = T("多雲", "多云", "Partly cloudy", "一部曇り", "구름 조금", "Teils bewölkt", "Малооблачно", "Algo nublado", "Poucas nuvens", "Éclaircies"),
        ["Weather.Cloudy"] = T("陰天", "阴天", "Cloudy", "曇り", "흐림", "Bewölkt", "Облачно", "Nublado", "Nublado", "Nuageux"),
        ["Weather.Fog"] = T("霧", "雾", "Fog", "霧", "안개", "Nebel", "Туман", "Niebla", "Neblina", "Brouillard"),
        ["Weather.Drizzle"] = T("毛毛雨", "毛毛雨", "Drizzle", "霧雨", "이슬비", "Nieselregen", "Морось", "Llovizna", "Garoa", "Bruine"),
        ["Weather.Rain"] = T("雨", "雨", "Rain", "雨", "비", "Regen", "Дождь", "Lluvia", "Chuva", "Pluie"),
        ["Weather.Snow"] = T("雪", "雪", "Snow", "雪", "눈", "Schnee", "Снег", "Nieve", "Neve", "Neige"),
        ["Weather.Thunder"] = T("雷雨", "雷雨", "Thunderstorm", "雷雨", "뇌우", "Gewitter", "Гроза", "Tormenta", "Tempestade", "Orage"),
    };
}
