using System;
using System.Collections.Generic;

namespace DeadSpace.UI
{
    /// <summary>
    /// The port's own text (its options, prompts and dialogs, which the original never had) in the game's eight
    /// languages: written for the port, so kept here rather than in the game's string tables. Looked up by the
    /// English, in the language of the game's text (<see cref="Locale"/>). "Label (note)" and "Label 3" are put
    /// together from their parts; anything not here (numbers, resolutions, upscaler names) stays as it is.
    /// </summary>
    public static class PortText
    {
        /// <summary>The language of the game's text (GameAssets.Locale).</summary>
        public static string Locale { get; set; } = "en-us";

        // Columns after the English, in this order.
        private static readonly string[] Columns = { "de-de", "es-es", "fr-fr", "it-it", "ja-jp", "ko-kr", "zh-cn" };

        private static readonly string[][] Rows =
        {
            new[] { "Borderless", "Rahmenlos", "Sin bordes", "Sans bordure", "Senza bordi", "ボーダーレス", "테두리 없음", "无边框" },
            new[] { "Full screen", "Vollbild", "Pantalla completa", "Plein écran", "Schermo intero", "フルスクリーン", "전체 화면", "全屏" },
            new[] { "Windowed", "Fenster", "Ventana", "Fenêtré", "Finestra", "ウィンドウ", "창 모드", "窗口" },
            new[] { "Off", "Aus", "No", "Non", "No", "オフ", "끔", "关" },
            new[] { "On", "An", "Sí", "Oui", "Sì", "オン", "켬", "开" },
            new[] { "None", "Keine", "Ninguno", "Aucun", "Nessuno", "なし", "없음", "无" },
            new[] { "Texture upscaling", "Textur-Hochskalierung", "Escalado de texturas", "Mise à l'échelle des textures", "Upscaling texture", "テクスチャ拡大", "텍스처 업스케일", "纹理放大" },
            new[] { "Resolution", "Auflösung", "Resolución", "Résolution", "Risoluzione", "解像度", "해상도", "分辨率" },
            new[] { "Display", "Bildschirm", "Pantalla", "Écran", "Schermo", "ディスプレイ", "디스플레이", "显示器" },
            new[] { "VSync", "VSync", "VSync", "VSync", "VSync", "垂直同期", "수직 동기화", "垂直同步" },
            new[] { "Frame cap", "Bildratenlimit", "Límite de FPS", "Limite d'images", "Limite FPS", "フレームレート上限", "프레임 제한", "帧率上限" },
            new[] { "Upscaler", "Upscaler", "Reescalador", "Upscaler", "Upscaler", "アップスケーラー", "업스케일러", "超分辨率" },
            new[] { "Upscaler mode", "Upscaler-Modus", "Modo de reescalado", "Mode d'upscaling", "Modalità upscaler", "アップスケーラーモード", "업스케일러 모드", "超分辨率模式" },
            new[] { "FSR 1 sharpness", "FSR-1-Schärfe", "Nitidez de FSR 1", "Netteté FSR 1", "Nitidezza FSR 1", "FSR 1 シャープネス", "FSR 1 선명도", "FSR 1 锐化" },
            new[] { "Anti-aliasing", "Kantenglättung", "Antialiasing", "Anticrénelage", "Antialiasing", "アンチエイリアス", "안티앨리어싱", "抗锯齿" },
            new[] { "Render scale", "Renderskalierung", "Escala de renderizado", "Échelle de rendu", "Scala di rendering", "レンダリングスケール", "렌더링 배율", "渲染比例" },
            new[] { "By upscaler", "Durch Upscaler", "Según reescalador", "Par l'upscaler", "Dall'upscaler", "アップスケーラー任せ", "업스케일러 따름", "由超分辨率决定" },
            new[] { "Field of view", "Sichtfeld", "Campo de visión", "Champ de vision", "Campo visivo", "視野角", "시야각", "视野" },
            new[] { "Original", "Original", "Original", "Original", "Originale", "オリジナル", "원본", "原版" },
            new[] { "Motion blur", "Bewegungsunschärfe", "Desenfoque de movimiento", "Flou de mouvement", "Sfocatura movimento", "モーションブラー", "모션 블러", "动态模糊" },
            new[] { "Film grain", "Filmkorn", "Grano de película", "Grain de film", "Grana pellicola", "フィルムグレイン", "필름 그레인", "胶片颗粒" },
            new[] { "Bloom", "Bloom", "Resplandor", "Flou lumineux", "Bloom", "ブルーム", "블룸", "泛光" },
            new[] { "Ambient occlusion", "Umgebungsverdeckung", "Oclusión ambiental", "Occlusion ambiante", "Occlusione ambientale", "アンビエントオクルージョン", "앰비언트 오클루전", "环境光遮蔽" },
            new[] { "Vignette", "Vignette", "Viñeta", "Vignettage", "Vignettatura", "ビネット", "비네트", "暗角" },
            new[] { "Chromatic aberration", "Chromatische Aberration", "Aberración cromática", "Aberration chromatique", "Aberrazione cromatica", "色収差", "색수차", "色差" },
            new[] { "Reflections", "Spiegelungen", "Reflejos", "Reflets", "Riflessi", "反射", "반사", "反射" },
            new[] { "Anisotropic filtering", "Anisotrope Filterung", "Filtrado anisotrópico", "Filtrage anisotrope", "Filtro anisotropico", "異方性フィルタリング", "비등방성 필터링", "各向异性过滤" },
            new[] { "Gyro aiming", "Gyro-Zielen", "Apuntado con giroscopio", "Visée gyroscopique", "Mira con giroscopio", "ジャイロ照準", "자이로 조준", "陀螺仪瞄准" },
            new[] { "Vibration", "Vibration", "Vibración", "Vibrations", "Vibrazione", "振動", "진동", "振动" },
            new[] { "HUD area", "HUD-Bereich", "Área del HUD", "Zone du HUD", "Area HUD", "HUD領域", "HUD 영역", "HUD 区域" },
            new[] { "Full width", "Volle Breite", "Ancho completo", "Pleine largeur", "Larghezza piena", "全幅", "전체 너비", "全宽" },
            new[] { "HD textures", "HD-Texturen", "Texturas HD", "Textures HD", "Texture HD", "HDテクスチャ", "HD 텍스처", "高清纹理" },
            new[] { "iPad only", "Nur iPad", "Solo iPad", "iPad uniquement", "Solo iPad", "iPadのみ", "iPad 전용", "仅限 iPad" },
            new[] { "Texture overrides", "Textur-Ersetzungen", "Texturas personalizadas", "Textures personnalisées", "Texture personalizzate", "テクスチャ差し替え", "텍스처 교체", "纹理替换" },
            new[] { "Super enemy skins", "Super-Gegnerskins", "Aspectos de enemigos súper", "Apparences d'ennemis super", "Skin nemici super", "スーパー敵スキン", "슈퍼 적 스킨", "超级敌人皮肤" },
            new[] { "Super skins", "Super-Skins", "Aspectos súper", "Apparences super", "Skin super", "スーパースキン", "슈퍼 스킨", "超级皮肤" },
            new[] { "Overrides folder", "Ersetzungsordner", "Carpeta de texturas", "Dossier des textures", "Cartella texture", "差し替えフォルダー", "교체 폴더", "替换文件夹" },
            new[] { "Open folder", "Ordner öffnen", "Abrir carpeta", "Ouvrir le dossier", "Apri cartella", "フォルダーを開く", "폴더 열기", "打开文件夹" },
            new[] { "Small", "Klein", "Pequeño", "Petit", "Piccolo", "小", "작게", "小" },
            new[] { "Normal", "Normal", "Normal", "Normal", "Normale", "標準", "보통", "正常" },
            new[] { "Large", "Groß", "Grande", "Grand", "Grande", "大", "크게", "大" },
            new[] { "Largest", "Am größten", "Máximo", "Très grand", "Massimo", "特大", "가장 크게", "特大" },
            new[] { "Swap button", "Wechseltaste", "Botón de cambio", "Touche d'échange", "Tasto di cambio", "切替ボタン", "전환 버튼", "切换按键" },
            new[] { "Always right", "Immer rechts", "Siempre derecha", "Toujours à droite", "Sempre a destra", "常に右", "항상 오른쪽", "始终靠右" },
            new[] { "Always left", "Immer links", "Siempre izquierda", "Toujours à gauche", "Sempre a sinistra", "常に左", "항상 왼쪽", "始终靠左" },
            new[] { "Light", "Hell", "Claro", "Clair", "Chiaro", "薄い", "밝게", "浅色" },
            new[] { "Dark", "Dunkel", "Oscuro", "Sombre", "Scuro", "濃い", "어둡게", "深色" },
            new[] { "Solid", "Deckend", "Opaco", "Opaque", "Opaco", "不透明", "불투명", "不透明" },
            new[] { "Subtitle size", "Untertitelgröße", "Tamaño de subtítulos", "Taille des sous-titres", "Dimensione sottotitoli", "字幕サイズ", "자막 크기", "字幕大小" },
            new[] { "Subtitle box", "Untertitelhintergrund", "Fondo de subtítulos", "Fond des sous-titres", "Sfondo sottotitoli", "字幕背景", "자막 배경", "字幕背景" },
            new[] { "Camera", "Kamera", "Cámara", "Caméra", "Telecamera", "カメラ", "카메라", "镜头" },
            new[] { "Free look", "Freie Sicht", "Vista libre", "Vue libre", "Visuale libera", "フリールック", "자유 시점", "自由视角" },
            new[] { "Crosshair", "Fadenkreuz", "Punto de mira", "Réticule", "Mirino", "照準", "조준선", "准星" },
            new[] { "When needed", "Bei Bedarf", "Cuando haga falta", "Si nécessaire", "Quando serve", "必要な時", "필요할 때", "需要时" },
            new[] { "Language", "Sprache", "Idioma", "Langue", "Lingua", "言語", "언어", "语言" },
            new[] { "Touch controls", "Touch-Steuerung", "Controles táctiles", "Commandes tactiles", "Comandi touch", "タッチ操作", "터치 조작", "触屏操作" },
            new[] { "Camera shoulder", "Kamera-Schulter", "Hombro de cámara", "Épaule de la caméra", "Spalla telecamera", "カメラの肩", "카메라 어깨", "镜头肩位" },
            new[] { "Run zoom-out", "Herauszoomen beim Rennen", "Alejar al correr", "Zoom arrière en courant", "Zoom indietro in corsa", "走行時ズームアウト", "달리기 줌아웃", "奔跑时拉远" },
            new[] { "Aim kick", "Rückstoß beim Zielen", "Retroceso al apuntar", "Recul en visée", "Rinculo in mira", "照準時の反動", "조준 반동", "瞄准后坐力" },
            new[] { "Ripper first person", "Ripper-Egosicht", "Sierra: vista subjetiva", "Découpeur en vue FPS", "Tagliatore: soggettiva", "リッパーの一人称視点", "리퍼 1인칭 시점", "绞肉枪第一人称" },
            new[] { "Corer first person", "Entkerner-Egosicht", "Desnucleador: subjetiva", "Forsma en vue FPS", "Estrattore: soggettiva", "コアラーの一人称視点", "추출기 1인칭 시점", "取芯器第一人称" },
            new[] { "Stick layout", "Stick-Belegung", "Disposición de sticks", "Disposition des sticks", "Layout levette", "スティック配置", "스틱 배치", "摇杆布局" },
            new[] { "Swap triggers and bumpers", "Trigger und Schultertasten tauschen", "Intercambiar gatillos y botones superiores", "Inverser gâchettes et boutons", "Scambia grilletti e dorsali", "トリガーとバンパーを入替", "트리거와 범퍼 교체", "交换扳机与肩键" },
            new[] { "Touch layout", "Touch-Anordnung", "Disposición táctil", "Disposition tactile", "Layout touch", "タッチ配置", "터치 배치", "触屏布局" },
            new[] { "Move on right", "Bewegung rechts", "Mover a la derecha", "Déplacement à droite", "Movimento a destra", "移動は右側", "오른쪽에서 이동", "右侧移动" },
            new[] { "Move on left", "Bewegung links", "Mover a la izquierda", "Déplacement à gauche", "Movimento a sinistra", "移動は左側", "왼쪽에서 이동", "左侧移动" },
            new[] { "Mirror menus", "Menüs spiegeln", "Reflejar menús", "Menus en miroir", "Menu speculari", "メニュー反転", "메뉴 좌우 반전", "菜单镜像" },
            new[] { "Low", "Niedrig", "Bajo", "Faible", "Basso", "低", "낮음", "低" },
            new[] { "Medium", "Mittel", "Medio", "Moyen", "Medio", "中", "중간", "中" },
            new[] { "High", "Hoch", "Alto", "Élevé", "Alto", "高", "높음", "高" },
            new[] { "Auto", "Auto", "Auto", "Auto", "Auto", "自動", "자동", "自动" },
            new[] { "Native", "Nativ", "Nativa", "Native", "Nativa", "ネイティブ", "네이티브", "原生" },
            new[] { "Quality", "Qualität", "Calidad", "Qualité", "Qualità", "品質", "품질", "质量" },
            new[] { "Balanced", "Ausgewogen", "Equilibrado", "Équilibré", "Bilanciato", "バランス", "균형", "平衡" },
            new[] { "Performance", "Leistung", "Rendimiento", "Performances", "Prestazioni", "パフォーマンス", "성능", "性能" },
            new[] { "Ultra performance", "Ultra-Leistung", "Rendimiento ultra", "Ultra performances", "Prestazioni ultra", "ウルトラパフォーマンス", "울트라 성능", "超级性能" },
            new[] { "Default", "Standard", "Predeterminado", "Par défaut", "Predefinito", "デフォルト", "기본", "默认" },
            new[] { "Southpaw", "Linkshänder", "Zurdo", "Gaucher", "Mancino", "サウスポー", "왼손잡이", "左手" },
            new[] { "Legacy", "Klassisch", "Clásico", "Classique", "Classico", "レガシー", "레거시", "经典" },
            new[] { "Legacy southpaw", "Klassisch Linkshänder", "Clásico zurdo", "Classique gaucher", "Classico mancino", "レガシー サウスポー", "레거시 왼손잡이", "经典左手" },
            new[] { "Graphics", "Grafik", "Gráficos", "Graphismes", "Grafica", "グラフィック", "그래픽", "图形" },
            new[] { "Sound", "Ton", "Sonido", "Son", "Audio", "サウンド", "사운드", "声音" },
            new[] { "Gameplay", "Spiel", "Jugabilidad", "Jeu", "Gioco", "ゲームプレイ", "게임플레이", "游戏" },
            new[] { "Controls", "Steuerung", "Controles", "Commandes", "Comandi", "操作", "조작", "操作" },
            new[] { "Accessibility", "Barrierefreiheit", "Accesibilidad", "Accessibilité", "Accessibilità", "アクセシビリティ", "접근성", "辅助功能" },
            new[] { "Brightness", "Helligkeit", "Brillo", "Luminosité", "Luminosità", "明るさ", "밝기", "亮度" },
            new[] { "Voice", "Stimmen", "Voces", "Voix", "Voci", "ボイス", "음성", "语音" },
            new[] { "Reset controls", "Steuerung zurücksetzen", "Restablecer controles", "Réinitialiser les commandes", "Ripristina comandi", "操作をリセット", "조작 초기화", "重置操作" },
            new[] { "Reset all", "Alle zurücksetzen", "Restablecer todo", "Tout réinitialiser", "Ripristina tutto", "すべてリセット", "모두 초기화", "全部重置" },
            new[] { "Press a key...", "Taste drücken...", "Pulsa una tecla...", "Appuyez sur une touche...", "Premi un tasto...", "キーを押してください...", "키를 누르세요...", "请按键..." },
            new[] { "Press a button...", "Taste drücken...", "Pulsa un botón...", "Appuyez sur un bouton...", "Premi un pulsante...", "ボタンを押してください...", "버튼을 누르세요...", "请按按钮..." },
            new[] { "Left stick", "Linker Stick", "Stick izquierdo", "Stick gauche", "Levetta sinistra", "左スティック", "왼쪽 스틱", "左摇杆" },
            new[] { "Move forward", "Vorwärts", "Avanzar", "Avancer", "Avanti", "前進", "앞으로", "前进" },
            new[] { "Move back", "Rückwärts", "Retroceder", "Reculer", "Indietro", "後退", "뒤로", "后退" },
            new[] { "Move left", "Nach links", "Izquierda", "Gauche", "Sinistra", "左移動", "왼쪽으로", "向左" },
            new[] { "Move right", "Nach rechts", "Derecha", "Droite", "Destra", "右移動", "오른쪽으로", "向右" },
            new[] { "Run", "Rennen", "Correr", "Courir", "Corri", "走る", "달리기", "奔跑" },
            new[] { "Quick turn", "Schnelle Wende", "Giro rápido", "Demi-tour", "Giro rapido", "クイックターン", "퀵턴", "快速转身" },
            new[] { "Aim", "Zielen", "Apuntar", "Viser", "Mira", "照準", "조준", "瞄准" },
            new[] { "Fire", "Feuern", "Disparar", "Tirer", "Spara", "射撃", "사격", "射击" },
            new[] { "Alt fire", "Alternativfeuer", "Disparo alternativo", "Tir secondaire", "Fuoco alternativo", "特殊射撃", "보조 사격", "副射击" },
            new[] { "Reload", "Nachladen", "Recargar", "Recharger", "Ricarica", "リロード", "재장전", "装填" },
            new[] { "Stasis", "Stase", "Estasis", "Stase", "Stasi", "ステイシス", "스테이시스", "静滞" },
            new[] { "Kinesis", "Kinese", "Kinesis", "Kinésie", "Cinesi", "キネシス", "키네시스", "动能" },
            new[] { "Use", "Benutzen", "Usar", "Utiliser", "Usa", "使う", "사용", "使用" },
            new[] { "Stomp", "Stampfen", "Pisotón", "Piétiner", "Pestone", "ストンプ", "짓밟기", "践踏" },
            new[] { "Zero-G jump", "Schwerelos-Sprung", "Salto en gravedad cero", "Saut en apesanteur", "Salto a gravità zero", "無重力ジャンプ", "무중력 점프", "零重力跳跃" },
            new[] { "Next weapon", "Nächste Waffe", "Arma siguiente", "Arme suivante", "Arma successiva", "次の武器", "다음 무기", "下一把武器" },
            new[] { "Previous weapon", "Vorherige Waffe", "Arma anterior", "Arme précédente", "Arma precedente", "前の武器", "이전 무기", "上一把武器" },
            new[] { "Weapon", "Waffe", "Arma", "Arme", "Arma", "武器", "무기", "武器" },
            new[] { "Locator", "Locator", "Localizador", "Localisateur", "Localizzatore", "ロケーター", "로케이터", "定位器" },
            new[] { "Swap shoulder", "Schulter wechseln", "Cambiar de hombro", "Changer d'épaule", "Cambia spalla", "肩を切替", "어깨 전환", "切换肩位" },
            new[] { "Pause", "Pause", "Pausa", "Pause", "Pausa", "ポーズ", "일시 정지", "暂停" },
            new[] { "next load", "beim nächsten Laden", "al cargar", "au prochain chargement", "al prossimo caricamento", "次回読み込み時", "다음 로드 시", "下次加载时" },
            new[] { "on leaving", "beim Verlassen", "al salir", "en quittant", "all'uscita", "終了時", "나갈 때", "退出时" },
            new[] { "applying", "wird angewendet", "aplicando", "application", "applicazione", "適用中", "적용 중", "应用中" },
            new[] { "reload", "neu laden", "recargar", "recharger", "ricarica", "再読み込み", "다시 로드", "重新加载" },
            new[] { "native", "nativ", "nativa", "native", "nativa", "ネイティブ", "네이티브", "原生" },
            new[] { "settings", "Einstellungen", "ajustes", "réglages", "impostazioni", "設定", "설정", "设置" },
            new[] { "AA only", "nur AA", "solo AA", "AA seulement", "solo AA", "AAのみ", "AA만", "仅抗锯齿" },
            new[] { "sharpen", "Schärfen", "nitidez", "netteté", "nitidezza", "シャープ", "선명화", "锐化" },
            new[] { "Open", "Öffnen", "Abrir", "Ouvrir", "Apri", "開く", "열기", "打开" },
            new[] { "Locked", "Verschlossen", "Bloqueado", "Verrouillé", "Bloccato", "ロック中", "잠김", "已锁定" },
            new[] { "Use lift", "Aufzug benutzen", "Usar ascensor", "Utiliser l'ascenseur", "Usa ascensore", "リフトを使う", "리프트 사용", "使用升降机" },
            new[] { "Call lift", "Aufzug rufen", "Llamar al ascensor", "Appeler l'ascenseur", "Chiama ascensore", "リフトを呼ぶ", "리프트 호출", "呼叫升降机" },
            new[] { "Cut open with", "Aufschneiden mit", "Cortar con", "Découper avec", "Taglia con", "切断", "절단", "切开" },
            new[] { "Shop", "Shop", "Tienda", "Boutique", "Negozio", "ショップ", "상점", "商店" },
            new[] { "Upgrade", "Aufrüsten", "Mejorar", "Améliorer", "Potenzia", "強化", "강화", "升级" },
            new[] { "Refill oxygen", "Sauerstoff auffüllen", "Recargar oxígeno", "Recharger l'oxygène", "Ricarica ossigeno", "酸素を補給", "산소 보충", "补充氧气" },
            new[] { "You can't carry any more of that.", "Davon kannst du nicht mehr tragen.", "No puedes llevar más de eso.", "Vous ne pouvez pas en porter davantage.", "Non puoi portarne altro.", "これ以上持てません。", "더 이상 가지고 다닐 수 없습니다.", "无法再携带更多。" },
            new[] { "That node isn't connected yet.", "Dieser Knoten ist noch nicht verbunden.", "Ese nodo aún no está conectado.", "Ce nœud n'est pas encore relié.", "Quel nodo non è ancora collegato.", "そのノードはまだ接続されていません。", "그 노드는 아직 연결되지 않았습니다.", "该节点尚未连接。" },
            new[] { "Save to Pictures", "In Bilder speichern", "Guardar en Imágenes", "Enregistrer dans Images", "Salva in Immagini", "ピクチャに保存", "사진에 저장", "保存到图片" },
            new[] { "Saved to your Pictures folder.", "Im Ordner „Bilder“ gespeichert.", "Guardado en tu carpeta Imágenes.", "Enregistré dans votre dossier Images.", "Salvato nella cartella Immagini.", "ピクチャフォルダーに保存しました。", "사진 폴더에 저장했습니다.", "已保存到图片文件夹。" },
            new[] { "The wallpaper couldn't be saved.", "Das Hintergrundbild konnte nicht gespeichert werden.", "No se pudo guardar el fondo de pantalla.", "Le fond d'écran n'a pas pu être enregistré.", "Impossibile salvare lo sfondo.", "壁紙を保存できませんでした。", "배경화면을 저장하지 못했습니다.", "无法保存壁纸。" },
            new[] { "Save this wallpaper to your Pictures folder?", "Dieses Hintergrundbild im Ordner „Bilder“ speichern?", "¿Guardar este fondo de pantalla en tu carpeta Imágenes?", "Enregistrer ce fond d'écran dans votre dossier Images ?", "Salvare questo sfondo nella cartella Immagini?", "この壁紙をピクチャフォルダーに保存しますか？", "이 배경화면을 사진 폴더에 저장할까요?", "将此壁纸保存到图片文件夹？" },
            new[] { "Put every control back to its default?", "Alle Steuerungen auf Standard zurücksetzen?", "¿Restablecer todos los controles a sus valores predeterminados?", "Rétablir toutes les commandes par défaut ?", "Ripristinare tutti i comandi predefiniti?", "すべての操作をデフォルトに戻しますか？", "모든 조작을 기본값으로 되돌릴까요?", "将所有操作恢复为默认？" },
            new[] { "Unlock All", "Alles freischalten", "Desbloquear todo", "Tout débloquer", "Sblocca tutto", "すべて解除", "모두 잠금 해제", "全部解锁" },
            new[] { "Reset Unlock", "Freischaltung zurücksetzen", "Restablecer desbloqueo", "Annuler le déblocage", "Annulla sblocco", "解除をリセット", "잠금 해제 초기화", "重置解锁" },
            new[] { "Lock the difficulties you haven't earned through gameplay again?", "Die Schwierigkeitsgrade, die du nicht im Spiel freigeschaltet hast, wieder sperren?", "¿Volver a bloquear las dificultades que no has conseguido jugando?", "Verrouiller à nouveau les difficultés que vous n'avez pas obtenues en jouant ?", "Bloccare di nuovo le difficoltà non ottenute giocando?", "プレイで獲得していない難易度を再びロックしますか？", "게임 플레이로 얻지 않은 난이도를 다시 잠글까요?", "重新锁定未通过游戏解锁的难度？" },
            new[] { "All difficulties can be unlocked through gameplay. If you'd like to unlock them right now, confirm.", "Alle Schwierigkeitsgrade lassen sich im Spiel freischalten. Bestätige, um sie jetzt freizuschalten.", "Todas las dificultades se pueden desbloquear jugando. Si quieres desbloquearlas ahora, confirma.", "Toutes les difficultés peuvent être débloquées en jouant. Pour les débloquer maintenant, confirmez.", "Tutte le difficoltà si sbloccano giocando. Per sbloccarle subito, conferma.", "すべての難易度はプレイで解除できます。今すぐ解除する場合は確認してください。", "모든 난이도는 게임 플레이로 잠금 해제할 수 있습니다. 지금 잠금 해제하려면 확인하세요.", "所有难度都可通过游戏解锁。如需立即解锁，请确认。" },
            new[] { "Damage Booster", "Schadensverstärker", "Potenciador de daño", "Amplificateur de dégâts", "Potenziatore danni", "ダメージブースター", "공격력 부스터", "伤害增强器" },
            new[] { "Description: An attack module for your RIG. Every weapon deals 25% more damage to Necromorphs.", "Beschreibung: Ein Angriffsmodul für deinen RIG. Jede Waffe richtet 25 % mehr Schaden bei Nekromorphs an.", "Descripción: Un módulo de ataque para tu RIG. Todas las armas hacen un 25 % más de daño a los necromorfos.", "Description : Un module d'attaque pour votre RIG. Chaque arme inflige 25 % de dégâts en plus aux Nécromorphes.", "Descrizione: Un modulo d'attacco per il tuo RIG. Ogni arma infligge il 25% di danni in più ai Necromorfi.", "説明：RIG用の攻撃モジュール。すべての武器のネクロモーフへのダメージが25%増加します。", "설명: RIG용 공격 모듈. 모든 무기가 네크로모프에게 25% 더 많은 피해를 줍니다.", "描述：RIG 的攻击模块。所有武器对尸变体的伤害提高 25%。" },
            new[] { "Defense Booster", "Verteidigungsverstärker", "Potenciador de defensa", "Amplificateur de défense", "Potenziatore difesa", "ディフェンスブースター", "방어력 부스터", "防御增强器" },
            new[] { "Description: A guard module for your RIG. You take 25% less damage.", "Beschreibung: Ein Schutzmodul für deinen RIG. Du erleidest 25 % weniger Schaden.", "Descripción: Un módulo de protección para tu RIG. Recibes un 25 % menos de daño.", "Description : Un module de protection pour votre RIG. Vous subissez 25 % de dégâts en moins.", "Descrizione: Un modulo di protezione per il tuo RIG. Subisci il 25% di danni in meno.", "説明：RIG用の防御モジュール。受けるダメージが25%減少します。", "설명: RIG용 방어 모듈. 받는 피해가 25% 줄어듭니다.", "描述：RIG 的防护模块。受到的伤害降低 25%。" },
            new[] { "Credit Booster", "Credit-Verstärker", "Potenciador de créditos", "Amplificateur de crédits", "Potenziatore crediti", "クレジットブースター", "크레딧 부스터", "信用点增强器" },
            new[] { "Description: A loot module for your RIG. Credits you find are worth 25% more.", "Beschreibung: Ein Beutemodul für deinen RIG. Gefundene Credits sind 25 % mehr wert.", "Descripción: Un módulo de botín para tu RIG. Los créditos que encuentras valen un 25 % más.", "Description : Un module de butin pour votre RIG. Les crédits trouvés valent 25 % de plus.", "Descrizione: Un modulo bottino per il tuo RIG. I crediti trovati valgono il 25% in più.", "説明：RIG用の収集モジュール。見つけたクレジットの価値が25%増加します。", "설명: RIG용 전리품 모듈. 찾은 크레딧의 가치가 25% 늘어납니다.", "描述：RIG 的战利品模块。找到的信用点价值提高 25%。" },
            new[] { "[Remove]", "[Entfernen]", "[Quitar]", "[Retirer]", "[Rimuovi]", "[外す]", "[제거]", "[移除]" },
            new[] { "This was paid DLC in the original. If you bought it, claim it free. If not, please earn it in the Store for 200,000 credits, in the original's spirit. Claim it now?", "Das war im Original kostenpflichtiger DLC. Wenn du ihn gekauft hast, hol ihn dir kostenlos. Wenn nicht, verdiene ihn bitte im Sinne des Originals im Shop für 200.000 Credits. Jetzt holen?", "Esto era DLC de pago en el original. Si lo compraste, consíguelo gratis. Si no, gánalo en la tienda por 200.000 créditos, con el espíritu del original. ¿Conseguirlo ahora?", "C'était un DLC payant dans l'original. Si vous l'avez acheté, récupérez-le gratuitement. Sinon, gagnez-le à la boutique pour 200 000 crédits, dans l'esprit de l'original. Le récupérer maintenant ?", "Era un DLC a pagamento nell'originale. Se l'hai acquistato, riscattalo gratis. Altrimenti, guadagnalo nel negozio per 200.000 crediti, nello spirito dell'originale. Riscattarlo ora?", "これはオリジナル版の有料DLCでした。購入済みなら無料で受け取ってください。未購入なら、オリジナルに倣ってショップで200,000クレジットで入手してください。今すぐ受け取りますか？", "원작에서는 유료 DLC였습니다. 구매했다면 무료로 받으세요. 그렇지 않다면 원작의 취지대로 상점에서 200,000 크레딧으로 얻어 주세요. 지금 받을까요?", "这在原版中是付费 DLC。如果你买过，可免费领取。如果没有，请按原版的精神在商店用 200,000 信用点获得。现在领取？" },
            new[] { "This was paid DLC in the original and can't be earned in the game. If you bought it, claim it free. If not, please play without it, in the original's spirit. Claim it now?", "Das war im Original kostenpflichtiger DLC und lässt sich im Spiel nicht verdienen. Wenn du ihn gekauft hast, hol ihn dir kostenlos. Wenn nicht, spiel bitte im Sinne des Originals ohne ihn. Jetzt holen?", "Esto era DLC de pago en el original y no se puede conseguir jugando. Si lo compraste, consíguelo gratis. Si no, juega sin él, con el espíritu del original. ¿Conseguirlo ahora?", "C'était un DLC payant dans l'original, impossible à gagner en jeu. Si vous l'avez acheté, récupérez-le gratuitement. Sinon, jouez sans, dans l'esprit de l'original. Le récupérer maintenant ?", "Era un DLC a pagamento nell'originale e non si può ottenere giocando. Se l'hai acquistato, riscattalo gratis. Altrimenti, gioca senza, nello spirito dell'originale. Riscattarlo ora?", "これはオリジナル版の有料DLCで、ゲーム内では入手できません。購入済みなら無料で受け取ってください。未購入なら、オリジナルに倣ってなしでプレイしてください。今すぐ受け取りますか？", "원작에서는 유료 DLC였으며 게임에서 얻을 수 없습니다. 구매했다면 무료로 받으세요. 그렇지 않다면 원작의 취지대로 없이 플레이해 주세요. 지금 받을까요?", "这在原版中是付费 DLC，无法在游戏中获得。如果你买过，可免费领取。如果没有，请按原版的精神不使用它。现在领取？" },
            new[] { "Game Files", "Spieldateien", "Archivos del juego", "Fichiers du jeu", "File di gioco", "ゲームファイル", "게임 파일", "游戏文件" },
            new[] { "Are you sure you want to exit?", "Möchtest du das Spiel wirklich beenden?", "¿Seguro que quieres salir?", "Voulez-vous vraiment quitter ?", "Vuoi davvero uscire?", "本当に終了しますか？", "정말 종료하시겠습니까?", "确定要退出吗？" },
        };

        private static Dictionary<string, string[]> _byEnglish;

        /// <summary><paramref name="english"/> in the current language, or as it is if there is no translation.</summary>
        public static string T(string english)
        {
            if (string.IsNullOrEmpty(english) || Locale == "en-us") return english;
            var column = Array.IndexOf(Columns, Locale);
            if (column < 0) return english;
            if (_byEnglish == null)
            {
                _byEnglish = new Dictionary<string, string[]>(StringComparer.Ordinal);
                foreach (var row in Rows) _byEnglish[row[0]] = row;
            }
            if (_byEnglish.TryGetValue(english, out var found)) return found[column + 1];
            // "Texture upscaling (next load)", "Resolution (native)": each part on its own.
            var open = english.LastIndexOf(" (", StringComparison.Ordinal);
            if (open > 0 && english.EndsWith(")", StringComparison.Ordinal))
                return T(english.Substring(0, open)) + " (" + T(english.Substring(open + 2, english.Length - open - 3)) + ")";
            // "Weapon 3", "Graphics  1/2": the words, then the number.
            var space = english.LastIndexOf(' ');
            if (space > 0 && space < english.Length - 1 && char.IsDigit(english[space + 1]))
            {
                var head = english.Substring(0, space).TrimEnd();
                var translated = T(head);
                if (!ReferenceEquals(translated, head) && translated != head) return translated + english.Substring(head.Length);
            }
            return english;
        }
    }
}
