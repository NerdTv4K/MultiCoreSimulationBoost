using System;
using System.Collections.Generic;

namespace Watki
{
    // Tłumaczenia na pozostałe języki gry (poza PL i EN, które są w kodzie przy Mod.T).
    // Klucz = tekst angielski z Mod.T; brak wpisu → zostaje angielski.
    // Kolejność: de, es, fr, ko, pt (brazylijski), ru, zh (uproszczony) – tak jak lista języków w grze.
    // Opcje: tekst przełącznika do pierwszego „ – ” to napis, reszta to opis – tłumaczenia trzymają ten podział.
    internal static class Tlumaczenia
    {
        private static readonly string[] Jezyki = { "de", "es", "fr", "ko", "pt", "ru", "zh" };
        private static Dictionary<string, string[]> slownik;

        internal static string Daj(string en, string jezyk)
        {
            try
            {
                int i = Array.IndexOf(Jezyki, jezyk);
                if (i < 0) return en;
                if (slownik == null) slownik = Zbuduj();
                return slownik.TryGetValue(en, out var t) && i < t.Length && !string.IsNullOrEmpty(t[i]) ? t[i] : en;
            }
            catch { return en; }
        }

        private static void D(Dictionary<string, string[]> d, string en, params string[] t) => d[en] = t;

        private static Dictionary<string, string[]> Zbuduj()
        {
            var d = new Dictionary<string, string[]>();
            const string N = Mod.Nazwa;

            D(d, "Faster simulation of big cities: many CPU cores and fewer stutters.",
                "Schnellere Simulation großer Städte: viele CPU-Kerne und weniger Ruckler.",
                "Simulación más rápida de ciudades grandes: muchos núcleos de CPU y menos tirones.",
                "Simulation plus rapide des grandes villes : plusieurs cœurs CPU et moins de saccades.",
                "대도시 시뮬레이션 가속: 여러 CPU 코어 사용, 끊김 감소.",
                "Simulação mais rápida de cidades grandes: vários núcleos de CPU e menos travadas.",
                "Более быстрая симуляция больших городов: много ядер процессора и меньше рывков.",
                "大城市模拟更快：使用多个 CPU 核心，卡顿更少。");

            // --- Opcje ---
            D(d, "Simulation on many cores (CPU: {0} threads)",
                "Simulation auf vielen Kernen (CPU: {0} Threads)",
                "Simulación en muchos núcleos (CPU: {0} hilos)",
                "Simulation sur plusieurs cœurs (CPU : {0} threads)",
                "여러 코어에서 시뮬레이션 (CPU: {0} 스레드)",
                "Simulação em vários núcleos (CPU: {0} threads)",
                "Симуляция на многих ядрах (процессор: {0} потоков)",
                "多核模拟（CPU：{0} 线程）");
            D(d, "Automatic ({0}) – recommended",
                "Automatisch ({0}) – empfohlen", "Automático ({0}) – recomendado", "Automatique ({0}) – recommandé",
                "자동 ({0}) – 권장", "Automático ({0}) – recomendado", "Автоматически ({0}) – рекомендуется", "自动（{0}）– 推荐");
            D(d, "Simulation threads (change applies after restarting the game)",
                "Simulations-Threads (Änderung wirkt nach Neustart des Spiels)",
                "Hilos de simulación (el cambio se aplica tras reiniciar el juego)",
                "Threads de simulation (changement appliqué après redémarrage du jeu)",
                "시뮬레이션 스레드 (변경은 게임 재시작 후 적용)",
                "Threads de simulação (a mudança vale após reiniciar o jogo)",
                "Потоки симуляции (изменение действует после перезапуска игры)",
                "模拟线程（更改在重启游戏后生效）");
            D(d, "Simulation threads",
                "Simulations-Threads", "Hilos de simulación", "Threads de simulation", "시뮬레이션 스레드",
                "Threads de simulação", "Потоки симуляции", "模拟线程");
            D(d, "Change applies after restarting the game.",
                "Die Änderung wirkt nach einem Neustart des Spiels.", "El cambio se aplica tras reiniciar el juego.",
                "Le changement s'applique après le redémarrage du jeu.", "변경은 게임을 다시 시작한 후 적용됩니다.",
                "A mudança vale após reiniciar o jogo.", "Изменение действует после перезапуска игры.", "更改在重启游戏后生效。");
            D(d, "Vehicles on many threads – cars, buses and trains are simulated in parallel, tile by tile. Works with TM:PE; turns itself off with other mods that change vehicle movement.",
                "Fahrzeuge auf vielen Threads – Autos, Busse und Züge werden parallel simuliert, Kachel für Kachel. Funktioniert mit TM:PE; schaltet sich bei anderen Mods, die die Fahrzeugbewegung ändern, selbst ab.",
                "Vehículos en muchos hilos – coches, autobuses y trenes se simulan en paralelo, casilla por casilla. Funciona con TM:PE; se desactiva solo con otros mods que cambian el movimiento de vehículos.",
                "Véhicules sur plusieurs threads – voitures, bus et trains sont simulés en parallèle, tuile par tuile. Fonctionne avec TM:PE ; se désactive seul avec d'autres mods qui modifient le déplacement des véhicules.",
                "여러 스레드에서 차량 처리 – 자동차, 버스, 기차를 타일별로 병렬 시뮬레이션합니다. TM:PE와 함께 작동하며, 차량 이동을 바꾸는 다른 모드가 있으면 자동으로 꺼집니다.",
                "Veículos em várias threads – carros, ônibus e trens são simulados em paralelo, bloco por bloco. Funciona com TM:PE; desliga sozinho com outros mods que mudam o movimento dos veículos.",
                "Транспорт на многих потоках – машины, автобусы и поезда симулируются параллельно, по клеткам города. Работает с TM:PE; сам отключается при других модах, меняющих движение транспорта.",
                "车辆多线程 – 汽车、公交和火车按地块并行模拟。兼容 TM:PE；遇到其他修改车辆移动的模组时自动关闭。");
            D(d, "CPU limit", "CPU-Limit", "Límite de CPU", "Limite CPU", "CPU 제한", "Limite de CPU", "Лимит процессора", "CPU 上限");
            D(d, "At most 80%: there is always CPU headroom left for the picture, the system and other programs – at 100% the whole computer would stutter.",
                "Höchstens 80 %: Es bleibt immer CPU-Reserve für Bild, System und andere Programme – bei 100 % würde der ganze Computer ruckeln.",
                "Como máximo 80 %: siempre queda margen de CPU para la imagen, el sistema y otros programas; al 100 % todo el ordenador daría tirones.",
                "80 % au maximum : il reste toujours de la marge CPU pour l'image, le système et les autres programmes – à 100 % tout l'ordinateur saccaderait.",
                "최대 80%: 화면, 시스템, 다른 프로그램을 위한 CPU 여유가 항상 남습니다. 100%면 컴퓨터 전체가 끊깁니다.",
                "No máximo 80%: sempre sobra CPU para a imagem, o sistema e outros programas – com 100% o computador inteiro travaria.",
                "Не больше 80%: всегда остаётся запас процессора для изображения, системы и других программ – при 100% подтормаживал бы весь компьютер.",
                "最多 80%：始终为画面、系统和其他程序保留 CPU 余量——100% 时整台电脑都会卡顿。");
            D(d, "The mod picks the number of threads for your CPU by itself: now {0} simulation threads and {1} pathfinding threads. It uses at most 75% of the CPU – the rest is left for the picture, the system and other programs, so the computer doesn't stutter.",
                "Der Mod wählt die Anzahl der Threads selbst passend zur CPU: jetzt {0} Simulations-Threads und {1} Wegfindungs-Threads. Er nutzt höchstens 75 % der CPU – der Rest bleibt für Bild, System und andere Programme, damit der Computer nicht ruckelt.",
                "El mod elige solo el número de hilos según tu CPU: ahora {0} hilos de simulación y {1} hilos de búsqueda de rutas. Usa como máximo el 75 % de la CPU; el resto queda para la imagen, el sistema y otros programas, así el ordenador no da tirones.",
                "Le mod choisit lui-même le nombre de threads selon ton processeur : actuellement {0} threads de simulation et {1} threads de recherche d'itinéraire. Il utilise au plus 75 % du processeur – le reste est laissé à l'image, au système et aux autres programmes, pour que l'ordinateur ne saccade pas.",
                "모드가 CPU에 맞춰 스레드 수를 스스로 정합니다: 현재 시뮬레이션 스레드 {0}개, 경로 탐색 스레드 {1}개. CPU를 최대 75%까지만 사용하고 나머지는 화면, 시스템, 다른 프로그램에 남겨 두므로 컴퓨터가 끊기지 않습니다.",
                "O mod escolhe sozinho o número de threads para o seu processador: agora {0} threads de simulação e {1} threads de busca de rotas. Usa no máximo 75% do processador – o resto fica para a imagem, o sistema e outros programas, para o computador não travar.",
                "Мод сам подбирает число потоков под процессор: сейчас {0} потоков симуляции и {1} потоков поиска путей. Он использует не больше 75% процессора – остальное остаётся для изображения, системы и других программ, поэтому компьютер не подтормаживает.",
                "模组会根据处理器自动选择线程数：当前 {0} 个模拟线程、{1} 个寻路线程。最多使用 75% 的 CPU——其余留给画面、系统和其他程序，电脑不会卡顿。");
            D(d, "Streaming mode – the mod leaves part of the CPU to your streaming or recording software (OBS, Streamlabs, etc.). The simulation slows down a little, but the game picture and the stream stay smooth. Applies immediately.",
                "Streaming-Modus – der Mod überlässt einen Teil der CPU deiner Streaming- oder Aufnahmesoftware (OBS, Streamlabs usw.). Die Simulation wird etwas langsamer, aber Spielbild und Stream bleiben flüssig. Wirkt sofort.",
                "Modo streaming – el mod deja parte de la CPU a tu programa de streaming o grabación (OBS, Streamlabs, etc.). La simulación va un poco más lenta, pero la imagen del juego y el stream siguen fluidos. Se aplica al instante.",
                "Mode streaming – le mod laisse une partie du processeur à ton logiciel de streaming ou d'enregistrement (OBS, Streamlabs, etc.). La simulation ralentit un peu, mais l'image du jeu et le stream restent fluides. Effet immédiat.",
                "스트리밍 모드 – 모드가 CPU 일부를 스트리밍·녹화 프로그램(OBS, Streamlabs 등)에 넘겨줍니다. 시뮬레이션은 조금 느려지지만 게임 화면과 방송은 부드럽게 유지됩니다. 즉시 적용됩니다.",
                "Modo stream – o mod deixa parte do processador para o seu programa de transmissão ou gravação (OBS, Streamlabs etc.). A simulação fica um pouco mais lenta, mas a imagem do jogo e a transmissão continuam fluidas. Aplica-se na hora.",
                "Режим стрима – мод отдаёт часть процессора программе для стриминга или записи (OBS, Streamlabs и т. п.). Симуляция немного замедляется, но картинка игры и стрим остаются плавными. Действует сразу.",
                "直播模式——模组把一部分 CPU 让给直播或录制软件（OBS、Streamlabs 等）。模拟会稍微变慢，但游戏画面和直播保持流畅。立即生效。");
            D(d, "maximum", "Maximum", "máximo", "maximum", "최대", "máximo", "максимум", "最大");
            D(d, "recommended", "empfohlen", "recomendado", "recommandé", "권장", "recomendado", "рекомендуется", "推荐");
            D(d, "The mod runs at most as many threads (simulation + pathfinding) as fit in this share of the CPU – the rest is left for the system and other programs. Now: {0} simulation threads, {1} pathfinding threads. Change applies after restarting the game.",
                "Der Mod startet höchstens so viele Threads (Simulation + Routensuche), wie in diesen Anteil der CPU passen – der Rest bleibt für das System und andere Programme. Jetzt: {0} Simulations-Threads, {1} Routensuche-Threads. Die Änderung wirkt nach einem Neustart des Spiels.",
                "El mod usa como máximo tantos hilos (simulación + rutas) como caben en esta parte de la CPU; el resto queda para el sistema y otros programas. Ahora: {0} hilos de simulación, {1} hilos de rutas. El cambio se aplica tras reiniciar el juego.",
                "Le mod lance au plus autant de threads (simulation + itinéraires) que cette part du CPU – le reste est laissé au système et aux autres programmes. Actuellement : {0} threads de simulation, {1} threads d'itinéraire. Le changement s'applique après le redémarrage du jeu.",
                "모드는 CPU의 이 비율에 들어가는 만큼만 스레드(시뮬레이션 + 경로 탐색)를 사용하고, 나머지는 시스템과 다른 프로그램에 남깁니다. 현재: 시뮬레이션 스레드 {0}개, 경로 탐색 스레드 {1}개. 변경은 게임을 다시 시작한 후 적용됩니다.",
                "O mod usa no máximo tantas threads (simulação + rotas) quanto cabem nesta parte da CPU – o resto fica para o sistema e outros programas. Agora: {0} threads de simulação, {1} threads de rotas. A mudança vale após reiniciar o jogo.",
                "Мод запускает не больше потоков (симуляция + маршруты), чем помещается в эту долю процессора, – остальное остаётся системе и другим программам. Сейчас: {0} потоков симуляции, {1} потоков маршрутов. Изменение действует после перезапуска игры.",
                "模组最多只使用这部分 CPU 能容纳的线程（模拟 + 寻路），其余留给系统和其他程序。当前：模拟线程 {0} 个，寻路线程 {1} 个。更改在重启游戏后生效。");
            D(d, "Even motion pace – cars and people on screen move at a steady pace instead of speeding up and slowing down when the simulation can't keep up with the chosen game speed.",
                "Gleichmäßiges Bewegungstempo – Autos und Menschen bewegen sich gleichmäßig, statt schneller und langsamer zu werden, wenn die Simulation mit der gewählten Spielgeschwindigkeit nicht mithält.",
                "Ritmo de movimiento uniforme – coches y personas se mueven a ritmo constante en vez de acelerar y frenar cuando la simulación no alcanza la velocidad de juego elegida.",
                "Rythme de mouvement régulier – voitures et habitants avancent à un rythme constant au lieu d'accélérer et ralentir quand la simulation ne suit pas la vitesse de jeu choisie.",
                "균일한 이동 속도 – 시뮬레이션이 선택한 게임 속도를 따라가지 못할 때 화면의 차량과 사람이 빨라졌다 느려졌다 하지 않고 일정한 속도로 움직입니다.",
                "Ritmo de movimento uniforme – carros e pessoas se movem em ritmo constante em vez de acelerar e frear quando a simulação não acompanha a velocidade de jogo escolhida.",
                "Ровный темп движения – машины и люди на экране движутся ровно, а не ускоряются и замедляются, когда симуляция не успевает за выбранной скоростью игры.",
                "均匀的移动节奏 – 当模拟跟不上所选游戏速度时，屏幕上的车辆和行人以稳定节奏移动，而不是忽快忽慢。");
            D(d, "Faster trees – distant tree images are redrawn only after a noticeable sun or camera movement (looks the same, fewer FPS drops).",
                "Schnellere Bäume – Bilder entfernter Bäume werden erst nach spürbarer Sonnen- oder Kamerabewegung neu gezeichnet (sieht gleich aus, weniger FPS-Einbrüche).",
                "Árboles más rápidos – las imágenes de árboles lejanos se redibujan solo tras un movimiento notable del sol o la cámara (se ve igual, menos caídas de FPS).",
                "Arbres plus rapides – les images des arbres lointains ne sont redessinées qu'après un mouvement net du soleil ou de la caméra (même apparence, moins de chutes de FPS).",
                "더 빠른 나무 – 먼 나무 이미지는 태양이나 카메라가 눈에 띄게 움직인 뒤에만 다시 그립니다 (모양은 같고 FPS 저하 감소).",
                "Árvores mais rápidas – imagens de árvores distantes só são redesenhadas após um movimento perceptível do sol ou da câmera (aparência igual, menos quedas de FPS).",
                "Быстрые деревья – изображения дальних деревьев перерисовываются только после заметного движения солнца или камеры (внешне без изменений, меньше просадок FPS).",
                "更快的树木 – 远处树木的图像只在太阳或镜头明显移动后才重绘（外观不变，FPS 下降更少）。");
            D(d, "Pedestrians and animals on many threads – movement of citizens is simulated in parallel like vehicles.",
                "Fußgänger und Tiere auf vielen Threads – die Bewegung der Bürger wird wie Fahrzeuge parallel simuliert.",
                "Peatones y animales en muchos hilos – el movimiento de los ciudadanos se simula en paralelo como los vehículos.",
                "Piétons et animaux sur plusieurs threads – le déplacement des habitants est simulé en parallèle comme les véhicules.",
                "여러 스레드에서 보행자와 동물 처리 – 시민의 이동을 차량처럼 병렬로 시뮬레이션합니다.",
                "Pedestres e animais em várias threads – o movimento dos cidadãos é simulado em paralelo como os veículos.",
                "Пешеходы и животные на многих потоках – движение жителей симулируется параллельно, как транспорт.",
                "行人和动物多线程 – 市民的移动像车辆一样并行模拟。");
            D(d, "Buildings on many threads – production, jobs and services of buildings are simulated in parallel.",
                "Gebäude auf vielen Threads – Produktion, Arbeitsplätze und Dienste der Gebäude werden parallel simuliert.",
                "Edificios en muchos hilos – producción, empleos y servicios de los edificios se simulan en paralelo.",
                "Bâtiments sur plusieurs threads – production, emplois et services des bâtiments sont simulés en parallèle.",
                "여러 스레드에서 건물 처리 – 건물의 생산, 일자리, 서비스를 병렬로 시뮬레이션합니다.",
                "Edifícios em várias threads – produção, empregos e serviços dos edifícios são simulados em paralelo.",
                "Здания на многих потоках – производство, рабочие места и услуги зданий симулируются параллельно.",
                "建筑多线程 – 建筑的生产、就业和服务并行模拟。");
            D(d, "Residents on many threads – ageing, health, jobs, school and families of residents are simulated in parallel, grouped by home tile. Tourists and residents changed by other mods use the normal path.",
                "Bewohner auf vielen Threads – Altern, Gesundheit, Arbeit, Schule und Familien der Bewohner werden parallel simuliert, nach Kachel des Zuhauses. Touristen und von anderen Mods geänderte Bewohner laufen wie bisher.",
                "Residentes en muchos hilos – envejecimiento, salud, trabajo, escuela y familias de los residentes se simulan en paralelo, agrupados por la casilla de su hogar. Los turistas y los residentes modificados por otros mods siguen el camino normal.",
                "Habitants sur plusieurs threads – vieillissement, santé, travail, école et familles des habitants sont simulés en parallèle, regroupés par case du domicile. Les touristes et les habitants modifiés par d'autres mods suivent le chemin normal.",
                "여러 스레드에서 주민 처리 – 주민의 노화, 건강, 일자리, 학교, 가족을 집 타일별로 병렬 시뮬레이션합니다. 관광객과 다른 모드가 변경한 주민은 기존 방식으로 처리됩니다.",
                "Moradores em várias threads – envelhecimento, saúde, trabalho, escola e famílias dos moradores são simulados em paralelo, agrupados pelo bloco da casa. Turistas e moradores alterados por outros mods seguem o caminho normal.",
                "Жители на многих потоках – старение, здоровье, работа, учёба и семьи жителей симулируются параллельно, по клетке дома. Туристы и жители, изменённые другими модами, обрабатываются как обычно.",
                "居民多线程 – 居民的衰老、健康、工作、上学和家庭按住宅所在地块并行模拟。游客和被其他模组修改的居民按原方式处理。");
            D(d, "Influence maps (noise, land value, service coverage) on a separate thread, alongside vehicles.",
                "Einflusskarten (Lärm, Bodenwert, Abdeckung der Dienste) auf einem eigenen Thread, parallel zu den Fahrzeugen.",
                "Mapas de influencia (ruido, valor del suelo, cobertura de servicios) en un hilo aparte, junto a los vehículos.",
                "Cartes d'influence (bruit, valeur foncière, couverture des services) sur un thread séparé, en parallèle des véhicules.",
                "영향 지도 (소음, 지가, 서비스 범위)를 별도 스레드에서 차량과 동시에 계산합니다.",
                "Mapas de influência (ruído, valor do terreno, cobertura de serviços) numa thread separada, junto com os veículos.",
                "Карты влияния (шум, стоимость земли, охват услуг) на отдельном потоке, параллельно с транспортом.",
                "影响地图 (噪音、地价、服务覆盖) 在单独线程上与车辆同时计算。");
            D(d, "More pathfinding threads ({0} instead of 4) – vehicles wait less for a route. Applies when a city is loaded.",
                "Mehr Routensuche-Threads ({0} statt 4) – Fahrzeuge warten kürzer auf eine Route. Wirkt beim Laden einer Stadt.",
                "Más hilos de búsqueda de rutas ({0} en vez de 4) – los vehículos esperan menos una ruta. Se aplica al cargar una ciudad.",
                "Plus de threads de recherche d'itinéraire ({0} au lieu de 4) – les véhicules attendent moins un itinéraire. S'applique au chargement d'une ville.",
                "경로 탐색 스레드 증가 ({0}개, 기본 4개) – 차량이 경로를 덜 기다립니다. 도시를 불러올 때 적용됩니다.",
                "Mais threads de busca de rotas ({0} em vez de 4) – os veículos esperam menos por uma rota. Vale ao carregar uma cidade.",
                "Больше потоков поиска маршрутов ({0} вместо 4) – транспорт меньше ждёт маршрута. Действует при загрузке города.",
                "更多寻路线程（{0} 个而非 4 个） – 车辆等待路线的时间更短。加载城市时生效。");
            D(d, "Faster vehicle loops – the game visits only existing vehicles instead of the whole array.",
                "Schnellere Fahrzeugschleifen – das Spiel besucht nur vorhandene Fahrzeuge statt des ganzen Arrays.",
                "Bucles de vehículos más rápidos – el juego recorre solo los vehículos existentes en vez de toda la tabla.",
                "Boucles de véhicules plus rapides – le jeu ne parcourt que les véhicules existants au lieu de tout le tableau.",
                "더 빠른 차량 루프 – 게임이 전체 배열 대신 존재하는 차량만 확인합니다.",
                "Loops de veículos mais rápidos – o jogo percorre só os veículos existentes em vez da tabela inteira.",
                "Быстрые циклы транспорта – игра перебирает только существующие машины, а не весь массив.",
                "更快的车辆循环 – 游戏只遍历存在的车辆，而不是整个数组。");
            D(d, "Smoothness (fewer stutters)",
                "Flüssigkeit (weniger Ruckler)", "Fluidez (menos tirones)", "Fluidité (moins de saccades)", "부드러움 (끊김 감소)",
                "Fluidez (menos travadas)", "Плавность (меньше рывков)", "流畅度（更少卡顿）");
            D(d, "Garbage-free interface – fixes a leak of draw buffers and needless allocations in the game UI. Looks the same. Applies after restarting the game.",
                "Interface ohne Speichermüll – behebt ein Leck von Zeichenpuffern und unnötige Speicheranforderungen in der Spieloberfläche. Sieht gleich aus. Wirkt nach Neustart des Spiels.",
                "Interfaz sin basura – corrige una fuga de búferes de dibujo y asignaciones innecesarias en la interfaz del juego. Se ve igual. Se aplica tras reiniciar el juego.",
                "Interface sans déchets mémoire – corrige une fuite de tampons de dessin et des allocations inutiles dans l'interface du jeu. Même apparence. S'applique après redémarrage du jeu.",
                "가비지 없는 인터페이스 – 게임 UI의 그리기 버퍼 누수와 불필요한 메모리 할당을 고칩니다. 모양은 같습니다. 게임 재시작 후 적용됩니다.",
                "Interface sem lixo de memória – corrige um vazamento de buffers de desenho e alocações desnecessárias na interface do jogo. Aparência igual. Vale após reiniciar o jogo.",
                "Интерфейс без мусора в памяти – исправляет утечку буферов отрисовки и лишние выделения памяти в интерфейсе игры. Внешне без изменений. Действует после перезапуска игры.",
                "无垃圾界面 – 修复游戏界面中绘制缓冲区泄漏和不必要的内存分配。外观不变。重启游戏后生效。");
            D(d, "Less frequent garbage collection – a reserve of up to {0} MB RAM (depending on free memory), so the game pauses to clean memory less often.",
                "Seltenere Speicherbereinigung – eine Reserve von bis zu {0} MB RAM (je nach freiem Speicher), damit das Spiel seltener zum Aufräumen anhält.",
                "Recolección de basura menos frecuente – una reserva de hasta {0} MB de RAM (según la memoria libre), así el juego se detiene menos para limpiar memoria.",
                "Nettoyage mémoire moins fréquent – une réserve jusqu'à {0} Mo de RAM (selon la mémoire libre), le jeu s'arrête donc moins souvent pour nettoyer.",
                "가비지 컬렉션 빈도 감소 – 최대 {0} MB RAM 예약(여유 메모리에 따라), 게임이 메모리 정리로 멈추는 횟수가 줄어듭니다.",
                "Coleta de lixo menos frequente – uma reserva de até {0} MB de RAM (conforme a memória livre), então o jogo para menos para limpar a memória.",
                "Более редкая сборка мусора – резерв до {0} МБ ОЗУ (в зависимости от свободной памяти), поэтому игра реже останавливается на очистку памяти.",
                "减少垃圾回收 – 预留最多 {0} MB 内存（取决于可用内存），游戏因清理内存而停顿的次数更少。");
            D(d, "Higher game priority – background programs don't steal cores from the simulation. Applies when a city is loaded.",
                "Höhere Spielpriorität – Hintergrundprogramme nehmen der Simulation keine Kerne weg. Wirkt beim Laden einer Stadt.",
                "Mayor prioridad del juego – los programas en segundo plano no quitan núcleos a la simulación. Se aplica al cargar una ciudad.",
                "Priorité du jeu plus élevée – les programmes en arrière-plan ne volent pas de cœurs à la simulation. S'applique au chargement d'une ville.",
                "게임 우선순위 상승 – 백그라운드 프로그램이 시뮬레이션 코어를 빼앗지 않습니다. 도시를 불러올 때 적용됩니다.",
                "Prioridade maior do jogo – programas em segundo plano não roubam núcleos da simulação. Vale ao carregar uma cidade.",
                "Повышенный приоритет игры – фоновые программы не отнимают ядра у симуляции. Действует при загрузке города.",
                "提高游戏优先级 – 后台程序不会抢占模拟的核心。加载城市时生效。");
            D(d, "Silence the repeated \"Vehicle not found\" message in the game log (less garbage in memory).",
                "Wiederholte Meldung „Vehicle not found“ im Spiel-Log stummschalten (weniger Speichermüll).",
                "Silenciar el mensaje repetido «Vehicle not found» en el registro del juego (menos basura en memoria).",
                "Masquer le message répété « Vehicle not found » dans le journal du jeu (moins de déchets mémoire).",
                "게임 로그의 반복되는 \"Vehicle not found\" 메시지 숨기기 (메모리 가비지 감소).",
                "Silenciar a mensagem repetida \"Vehicle not found\" no log do jogo (menos lixo na memória).",
                "Скрыть повторяющееся сообщение «Vehicle not found» в журнале игры (меньше мусора в памяти).",
                "屏蔽游戏日志中重复的 \"Vehicle not found\" 消息 (减少内存垃圾)。");
            D(d, "Overlay", "Übersicht", "Vista previa", "Aperçu", "오버레이", "Visualização", "Обзор", "概览");
            D(d, "Show thread overlay (shortcut: Alt+W)",
                "Thread-Übersicht anzeigen (Tastenkürzel: Alt+W)", "Mostrar vista de hilos (atajo: Alt+W)",
                "Afficher l'aperçu des threads (raccourci : Alt+W)", "스레드 오버레이 표시 (단축키: Alt+W)",
                "Mostrar visualização das threads (atalho: Alt+W)", "Показать обзор потоков (сочетание: Alt+W)", "显示线程概览（快捷键：Alt+W）");

            // --- Okno Alt+W ---
            D(d, "Simulation (main sim thread)", "Simulation (Haupt-Simulationsthread)", "Simulación (hilo principal)", "Simulation (thread principal)",
                "시뮬레이션 (주 스레드)", "Simulação (thread principal)", "Симуляция (основной поток)", "模拟（主模拟线程）");
            D(d, "Rendering, UI, mods", "Grafik, Oberfläche, Mods", "Gráficos, interfaz, mods", "Rendu, interface, mods",
                "렌더링, UI, 모드", "Gráficos, interface, mods", "Графика, интерфейс, моды", "渲染、界面、模组");
            D(d, "Influence maps", "Einflusskarten", "Mapas de influencia", "Cartes d'influence", "영향 지도", "Mapas de influência", "Карты влияния", "影响地图");
            D(d, "Simulation workers", "Simulations-Helfer", "Trabajadores de simulación", "Workers de simulation", "시뮬레이션 작업자",
                "Workers de simulação", "Рабочие потоки симуляции", "模拟工作线程");
            D(d, "Pathfinding", "Routensuche", "Búsqueda de rutas", "Recherche d'itinéraire", "경로 탐색", "Busca de rotas", "Поиск маршрутов", "寻路");
            D(d, "Other game threads", "Andere Spiel-Threads", "Otros hilos del juego", "Autres threads du jeu", "기타 게임 스레드",
                "Outras threads do jogo", "Другие потоки игры", "其他游戏线程");
            D(d, "Simulation thread – last minute (red = garbage collection)",
                "Simulationsthread – letzte Minute (rot = Speicherbereinigung)", "Hilo de simulación – último minuto (rojo = recolección de basura)",
                "Thread de simulation – dernière minute (rouge = nettoyage mémoire)", "시뮬레이션 스레드 – 최근 1분 (빨강 = 가비지 컬렉션)",
                "Thread de simulação – último minuto (vermelho = coleta de lixo)", "Поток симуляции – последняя минута (красное = сборка мусора)",
                "模拟线程 – 最近一分钟（红色 = 垃圾回收）");
            D(d, "Longest frame (scale 0–250 ms)", "Längster Frame (Skala 0–250 ms)", "Fotograma más largo (escala 0–250 ms)",
                "Image la plus longue (échelle 0–250 ms)", "가장 긴 프레임 (범위 0–250 ms)", "Quadro mais longo (escala 0–250 ms)",
                "Самый долгий кадр (шкала 0–250 мс)", "最长帧（刻度 0–250 ms）");
            D(d, "CPU threads used by each part of the game", "Von jedem Teil des Spiels genutzte CPU-Threads",
                "Hilos de CPU usados por cada parte del juego", "Threads CPU utilisés par chaque partie du jeu",
                "게임의 각 부분이 사용하는 CPU 스레드", "Threads de CPU usadas por cada parte do jogo",
                "Сколько потоков процессора занимает каждая часть игры", "游戏各部分占用的 CPU 线程");
            D(d, "show/hide", "anzeigen/ausblenden", "mostrar/ocultar", "afficher/masquer", "표시/숨기기", "mostrar/ocultar", "показать/скрыть", "显示/隐藏");
            D(d, "Simulation speed: {0:F0}% of target   ·   FPS: {1:F0}",
                "Simulationstempo: {0:F0}% des Ziels   ·   FPS: {1:F0}", "Velocidad de simulación: {0:F0}% del objetivo   ·   FPS: {1:F0}",
                "Vitesse de simulation : {0:F0}% de la cible   ·   FPS : {1:F0}", "시뮬레이션 속도: 목표의 {0:F0}%   ·   FPS: {1:F0}",
                "Velocidade da simulação: {0:F0}% do alvo   ·   FPS: {1:F0}", "Скорость симуляции: {0:F0}% от целевой   ·   FPS: {1:F0}",
                "模拟速度：目标的 {0:F0}%   ·   FPS：{1:F0}");
            D(d, "Simulation thread: {0:F0}%   ·   game uses {1} of {2} CPU threads",
                "Simulationsthread: {0:F0}%   ·   Spiel nutzt {1} von {2} CPU-Threads", "Hilo de simulación: {0:F0}%   ·   el juego usa {1} de {2} hilos de CPU",
                "Thread de simulation : {0:F0}%   ·   le jeu utilise {1} sur {2} threads CPU", "시뮬레이션 스레드: {0:F0}%   ·   게임이 CPU 스레드 {2}개 중 {1}개 사용",
                "Thread de simulação: {0:F0}%   ·   o jogo usa {1} de {2} threads de CPU", "Поток симуляции: {0:F0}%   ·   игра использует {1} из {2} потоков ЦП",
                "模拟线程：{0:F0}%   ·   游戏使用 {2} 个 CPU 线程中的 {1} 个");
            D(d, "Garbage collection: {0}/min   ·   longest frame: {1:F0} ms",
                "Speicherbereinigung: {0}/min   ·   längster Frame: {1:F0} ms", "Recolección de basura: {0}/min   ·   fotograma más largo: {1:F0} ms",
                "Nettoyage mémoire : {0}/min   ·   image la plus longue : {1:F0} ms", "가비지 컬렉션: {0}/분   ·   가장 긴 프레임: {1:F0} ms",
                "Coleta de lixo: {0}/min   ·   quadro mais longo: {1:F0} ms", "Сборка мусора: {0}/мин   ·   самый долгий кадр: {1:F0} мс",
                "垃圾回收：{0}/分钟   ·   最长帧：{1:F0} ms");

            // --- Okno powitalne ---
            D(d, "• Works with TM:PE: vehicles, pedestrians and buildings now run on many threads with TM:PE too (before, these parts turned themselves off because TM:PE changes the same game methods).\n• New: residents on many threads and better work sharing between threads – faster simulation of big cities.\n• CPU limit (default 75% of CPU threads) – the rest is left for the system, adjustable in options.\n• Even motion pace: cars no longer keep speeding up and slowing down when the simulation can't keep up (the game's render clock ran ahead of the simulation).\n• Fewer FPS drops: the game redrew the image of all trees almost every frame while the sun and camera moved.\n• Fixed a crash when leaving a city (mod threads kept working while other mods removed their patches).",
                "• Funktioniert mit TM:PE: Fahrzeuge, Fußgänger und Gebäude laufen jetzt auch mit TM:PE auf vielen Threads (vorher schalteten sich diese Teile ab, weil TM:PE dieselben Spielmethoden ändert).\n• Neu: Bewohner auf vielen Threads und bessere Arbeitsteilung zwischen den Threads – schnellere Simulation großer Städte.\n• CPU-Limit (standardmäßig 75 % der CPU-Threads) – der Rest bleibt für das System, einstellbar in den Optionen.\n• Gleichmäßiges Bewegungstempo: Autos werden nicht mehr ständig schneller und langsamer, wenn die Simulation nicht mithält (die Bildzeit des Spiels lief der Simulation davon).\n• Weniger FPS-Einbrüche: Das Spiel zeichnete das Bild aller Bäume fast jeden Frame neu, während sich Sonne und Kamera bewegten.\n• Absturz beim Verlassen einer Stadt behoben (Mod-Threads arbeiteten weiter, während andere Mods ihre Patches entfernten).",
                "• Funciona con TM:PE: vehículos, peatones y edificios ahora usan muchos hilos también con TM:PE (antes estas partes se desactivaban porque TM:PE cambia los mismos métodos del juego).\n• Nuevo: residentes en muchos hilos y mejor reparto del trabajo entre hilos: simulación más rápida de ciudades grandes.\n• Límite de CPU (por defecto 75 % de los hilos de CPU): el resto queda para el sistema, ajustable en opciones.\n• Ritmo de movimiento uniforme: los coches ya no aceleran y frenan constantemente cuando la simulación no da abasto (el reloj de imagen del juego se adelantaba a la simulación).\n• Menos caídas de FPS: el juego redibujaba la imagen de todos los árboles casi en cada fotograma mientras se movían el sol y la cámara.\n• Corregido un cierre al salir de una ciudad (los hilos del mod seguían trabajando mientras otros mods quitaban sus parches).",
                "• Fonctionne avec TM:PE : véhicules, piétons et bâtiments tournent désormais sur plusieurs threads aussi avec TM:PE (avant, ces parties se désactivaient car TM:PE modifie les mêmes méthodes du jeu).\n• Nouveau : habitants sur plusieurs threads et meilleur partage du travail entre threads – simulation plus rapide des grandes villes.\n• Limite CPU (par défaut 75 % des threads CPU) – le reste est laissé au système, réglable dans les options.\n• Rythme de mouvement régulier : les voitures n'accélèrent et ne ralentissent plus sans cesse quand la simulation ne suit pas (l'horloge d'affichage du jeu devançait la simulation).\n• Moins de chutes de FPS : le jeu redessinait l'image de tous les arbres presque à chaque image pendant le mouvement du soleil et de la caméra.\n• Correction d'un plantage en quittant une ville (les threads du mod continuaient pendant que d'autres mods retiraient leurs patchs).",
                "• TM:PE와 함께 작동: 이제 TM:PE가 있어도 차량, 보행자, 건물이 여러 스레드에서 처리됩니다 (이전에는 TM:PE가 같은 게임 메서드를 바꾸기 때문에 이 부분이 자동으로 꺼졌습니다).\n• 신규: 주민 다중 스레드 처리와 스레드 간 작업 분배 개선 – 대도시 시뮬레이션이 더 빨라졌습니다.\n• CPU 제한 (기본 CPU 스레드의 75%) – 나머지는 시스템용으로 남으며 옵션에서 바꿀 수 있습니다.\n• 균일한 이동 속도: 시뮬레이션이 따라가지 못할 때 차량이 계속 빨라졌다 느려졌다 하지 않습니다 (게임의 화면 시계가 시뮬레이션보다 앞서 갔습니다).\n• FPS 저하 감소: 태양과 카메라가 움직이는 동안 게임이 모든 나무 이미지를 거의 매 프레임 다시 그렸습니다.\n• 도시에서 나갈 때의 충돌 수정 (다른 모드가 패치를 제거하는 동안 모드 스레드가 계속 작업했습니다).",
                "• Funciona com TM:PE: veículos, pedestres e edifícios agora usam várias threads também com TM:PE (antes essas partes desligavam sozinhas porque o TM:PE muda os mesmos métodos do jogo).\n• Novo: moradores em várias threads e melhor divisão do trabalho entre threads – simulação mais rápida de cidades grandes.\n• Limite de CPU (padrão 75% das threads de CPU) – o resto fica para o sistema, ajustável nas opções.\n• Ritmo de movimento uniforme: os carros não aceleram e freiam mais o tempo todo quando a simulação não acompanha (o relógio de imagem do jogo se adiantava à simulação).\n• Menos quedas de FPS: o jogo redesenhava a imagem de todas as árvores quase a cada quadro enquanto o sol e a câmera se moviam.\n• Corrigido um travamento ao sair de uma cidade (as threads do mod continuavam trabalhando enquanto outros mods removiam seus patches).",
                "• Работает с TM:PE: транспорт, пешеходы и здания теперь считаются на многих потоках и с TM:PE (раньше эти части отключались, потому что TM:PE меняет те же методы игры).\n• Новое: жители на многих потоках и лучшее распределение работы между потоками – более быстрая симуляция больших городов.\n• Лимит процессора (по умолчанию 75% потоков ЦП) – остальное остаётся системе, меняется в настройках.\n• Ровный темп движения: машины больше не ускоряются и не замедляются постоянно, когда симуляция не успевает (часы отрисовки игры убегали вперёд симуляции).\n• Меньше просадок FPS: игра перерисовывала изображение всех деревьев почти каждый кадр при движении солнца и камеры.\n• Исправлен вылет при выходе из города (потоки мода продолжали работать, пока другие моды снимали свои патчи).",
                "• 兼容 TM:PE：现在即使有 TM:PE，车辆、行人和建筑也在多线程中运行（之前因为 TM:PE 修改了相同的游戏方法，这些部分会自动关闭）。\n• 新增：居民多线程处理，线程间分工更好——大城市模拟更快。\n• CPU 上限（默认 CPU 线程的 75%）——其余留给系统，可在选项中调整。\n• 均匀的移动节奏：模拟跟不上时，车辆不再忽快忽慢（游戏的画面时钟跑在模拟前面）。\n• FPS 下降更少：太阳和镜头移动时，游戏几乎每帧都重绘所有树木的图像。\n• 修复离开城市时的崩溃（其他模组移除补丁时，本模组线程仍在工作）。");
            D(d, "The game simulates almost the whole city on one CPU core. This mod spreads vehicles, pedestrians and buildings over many cores and removes sources of stutter. Nothing in your city changes – same rules, same traffic, nothing is stored in your save.",
                "Das Spiel simuliert fast die ganze Stadt auf einem CPU-Kern. Dieser Mod verteilt Fahrzeuge, Fußgänger und Gebäude auf viele Kerne und beseitigt Ruckler-Ursachen. In deiner Stadt ändert sich nichts – gleiche Regeln, gleicher Verkehr, nichts wird im Spielstand gespeichert.",
                "El juego simula casi toda la ciudad en un solo núcleo de CPU. Este mod reparte vehículos, peatones y edificios entre muchos núcleos y elimina causas de tirones. En tu ciudad no cambia nada: mismas reglas, mismo tráfico, nada se guarda en la partida.",
                "Le jeu simule presque toute la ville sur un seul cœur CPU. Ce mod répartit véhicules, piétons et bâtiments sur plusieurs cœurs et supprime des sources de saccades. Rien ne change dans votre ville – mêmes règles, même trafic, rien n'est stocké dans la sauvegarde.",
                "게임은 도시 거의 전체를 CPU 코어 하나에서 시뮬레이션합니다. 이 모드는 차량, 보행자, 건물을 여러 코어에 나누고 끊김 원인을 없앱니다. 도시는 그대로입니다 – 같은 규칙, 같은 교통, 저장 파일에 아무것도 기록하지 않습니다.",
                "O jogo simula quase a cidade inteira em um só núcleo de CPU. Este mod distribui veículos, pedestres e edifícios por vários núcleos e remove causas de travadas. Nada muda na sua cidade – mesmas regras, mesmo tráfego, nada é gravado no save.",
                "Игра считает почти весь город на одном ядре процессора. Этот мод распределяет транспорт, пешеходов и здания по многим ядрам и убирает источники рывков. В городе ничего не меняется – те же правила, тот же трафик, ничего не записывается в сохранение.",
                "游戏几乎把整座城市放在一个 CPU 核心上模拟。本模组把车辆、行人和建筑分配到多个核心，并消除卡顿来源。城市本身不变——相同规则、相同交通，不向存档写入任何内容。");
            D(d, "• Alt+W – overview window: how long each part of the simulation takes.\n• Options → " + N + " – every part can be turned off; thread count: Automatic (recommended).\n• TM:PE is supported. If another mod changes the same part of the game, that part turns itself off.",
                "• Alt+W – Übersichtsfenster: wie lange jeder Teil der Simulation dauert.\n• Optionen → " + N + " – jeder Teil lässt sich abschalten; Thread-Anzahl: Automatisch (empfohlen).\n• TM:PE wird unterstützt. Ändert ein anderer Mod denselben Teil des Spiels, schaltet sich dieser Teil selbst ab.",
                "• Alt+W – ventana de resumen: cuánto tarda cada parte de la simulación.\n• Opciones → " + N + ": cada parte se puede desactivar; número de hilos: Automático (recomendado).\n• TM:PE es compatible. Si otro mod cambia la misma parte del juego, esa parte se desactiva sola.",
                "• Alt+W – fenêtre d'aperçu : durée de chaque partie de la simulation.\n• Options → " + N + " – chaque partie peut être désactivée ; nombre de threads : Automatique (recommandé).\n• TM:PE est pris en charge. Si un autre mod modifie la même partie du jeu, cette partie se désactive seule.",
                "• Alt+W – 개요 창: 시뮬레이션 각 부분에 걸리는 시간.\n• 옵션 → " + N + " – 모든 부분을 끌 수 있습니다. 스레드 수: 자동 (권장).\n• TM:PE를 지원합니다. 다른 모드가 같은 부분을 바꾸면 그 부분은 자동으로 꺼집니다.",
                "• Alt+W – janela de visão geral: quanto tempo leva cada parte da simulação.\n• Opções → " + N + " – cada parte pode ser desligada; número de threads: Automático (recomendado).\n• TM:PE é suportado. Se outro mod muda a mesma parte do jogo, essa parte desliga sozinha.",
                "• Alt+W – окно обзора: сколько времени занимает каждая часть симуляции.\n• Настройки → " + N + " – каждую часть можно выключить; число потоков: Автоматически (рекомендуется).\n• TM:PE поддерживается. Если другой мод меняет ту же часть игры, эта часть отключается сама.",
                "• Alt+W – 概览窗口：模拟各部分耗时。\n• 选项 → " + N + "——每个部分都可关闭；线程数：自动（推荐）。\n• 支持 TM:PE。如果其他模组修改了游戏的同一部分，该部分会自动关闭。");
            D(d, "TEST version – back up your saves. Report problems on Discord (CPU, mod list, output_log.txt).",
                "TEST-Version – sichere deine Spielstände. Probleme bitte auf Discord melden (CPU, Modliste, output_log.txt).",
                "Versión de PRUEBA: haz copia de tus partidas. Informa de problemas en Discord (CPU, lista de mods, output_log.txt).",
                "Version TEST – sauvegardez vos parties. Signalez les problèmes sur Discord (CPU, liste des mods, output_log.txt).",
                "TEST 버전 – 저장 파일을 백업하세요. 문제는 Discord에 알려 주세요 (CPU, 모드 목록, output_log.txt).",
                "Versão de TESTE – faça backup dos seus saves. Relate problemas no Discord (CPU, lista de mods, output_log.txt).",
                "ТЕСТОВАЯ версия – сделайте копию сохранений. О проблемах пишите в Discord (процессор, список модов, output_log.txt).",
                "测试版——请备份存档。问题请在 Discord 反馈（CPU、模组列表、output_log.txt）。");

            // 1.3.0: lista zmian i akapit o zgodności.
            D(d, "• Fixed animations: fire, smoke, walking people, rain and lightning run at normal speed again.\n• Why: our mod evens out the simulation pace, but we did not match the animation pace to it. At x1 animations ran up to about 5 times too fast.\n• Before: flames and smoke disappeared almost at once, so fire was hardly visible, and people's legs moved strangely.\n• Now: animations keep the same pace as the simulation. In our test fire and smoke look like in the game without the mod.\n• From 1.3.0: compatible with TM:PE. Please report any errors on Discord.",
                "• Animationen korrigiert: Feuer, Rauch, Fußgänger, Regen und Blitze laufen wieder normal schnell.\n• Warum: Unser Mod gleicht das Tempo der Simulation aus, aber wir hatten das Tempo der Animationen nicht daran angepasst. Bei x1 liefen sie bis zu etwa 5-mal zu schnell.\n• Vorher: Flammen und Rauch verschwanden fast sofort, Feuer war kaum zu sehen, und die Beine der Leute bewegten sich seltsam.\n• Jetzt: Animationen laufen im selben Tempo wie die Simulation. In unserem Test sehen Feuer und Rauch aus wie im Spiel ohne Mod.\n• Seit 1.3.0: kompatibel mit TM:PE. Fehler bitte auf Discord melden.",
                "• Animaciones corregidas: fuego, humo, peatones, lluvia y rayos vuelven a su velocidad normal.\n• Por qué: nuestro mod iguala el ritmo de la simulación, pero no ajustamos a él el ritmo de las animaciones. En x1 iban hasta unas 5 veces demasiado rápido.\n• Antes: las llamas y el humo desaparecían casi al instante, el fuego apenas se veía y las piernas de la gente se movían raro.\n• Ahora: las animaciones van al mismo ritmo que la simulación. En nuestra prueba, el fuego y el humo se ven como en el juego sin el mod.\n• Desde 1.3.0: compatible con TM:PE. Si ves errores, infórmanos en Discord.",
                "• Animations corrigées : feu, fumée, piétons, pluie et éclairs ont retrouvé leur vitesse normale.\n• Pourquoi : notre mod régularise le rythme de la simulation, mais nous n'y avions pas adapté celui des animations. En x1, elles allaient jusqu'à environ 5 fois trop vite.\n• Avant : les flammes et la fumée disparaissaient presque aussitôt, le feu se voyait à peine et les jambes des gens bougeaient bizarrement.\n• Maintenant : les animations suivent le rythme de la simulation. Dans notre test, le feu et la fumée sont comme dans le jeu sans le mod.\n• Depuis 1.3.0 : compatible avec TM:PE. En cas d'erreur, signalez-la sur Discord.",
                "• 애니메이션 수정: 불, 연기, 보행자, 비, 번개가 다시 정상 속도로 움직입니다.\n• 이유: 저희 모드는 시뮬레이션 속도를 고르게 맞추지만, 애니메이션 속도를 거기에 맞추지 않았습니다. x1에서 애니메이션이 최대 약 5배 빠르게 재생되었습니다.\n• 이전: 불꽃과 연기가 거의 바로 사라져 불이 잘 보이지 않았고, 사람들의 다리가 이상하게 움직였습니다.\n• 현재: 애니메이션이 시뮬레이션과 같은 속도로 움직입니다. 테스트에서 불과 연기는 모드가 없는 게임과 같게 보입니다.\n• 1.3.0부터: TM:PE와 호환됩니다. 오류가 생기면 Discord에 알려 주세요.",
                "• Animações corrigidas: fogo, fumaça, pedestres, chuva e raios voltaram à velocidade normal.\n• Por quê: nosso mod uniformiza o ritmo da simulação, mas não ajustamos a ele o ritmo das animações. Em x1, elas iam até cerca de 5 vezes rápido demais.\n• Antes: as chamas e a fumaça sumiam quase na hora, o fogo mal aparecia e as pernas das pessoas se moviam de forma estranha.\n• Agora: as animações seguem o ritmo da simulação. No nosso teste, o fogo e a fumaça ficam como no jogo sem o mod.\n• Desde a 1.3.0: compatível com o TM:PE. Se aparecer algum erro, avise no Discord.",
                "• Исправлены анимации: огонь, дым, пешеходы, дождь и молнии снова идут с обычной скоростью.\n• Почему: наш мод выравнивает темп симуляции, но мы не подогнали под него темп анимаций. На x1 они шли примерно до 5 раз быстрее нужного.\n• Было: пламя и дым исчезали почти сразу, огонь был едва виден, а ноги людей двигались странно.\n• Стало: анимации идут в одном темпе с симуляцией. В нашем тесте огонь и дым выглядят как в игре без мода.\n• С версии 1.3.0: совместим с TM:PE. Об ошибках сообщайте в Discord.",
                "• 修复动画：火焰、烟雾、行人、雨和闪电恢复正常速度。\n• 原因：我们的模组让模拟节奏保持平稳，但没有让动画节奏与之匹配。x1 时动画最多快了约 5 倍。\n• 之前：火焰和烟雾几乎立刻消失，火几乎看不见，行人的腿部动作也很奇怪。\n• 现在：动画与模拟保持相同节奏。在我们的测试中，火和烟与未使用模组时的效果一致。\n• 自 1.3.0 起：兼容 TM:PE。如遇错误，请在 Discord 反馈。");
            D(d, "• Alt+W – overview window: how long each part of the simulation takes.\n• Options → " + N + " – every part can be turned off; threads are chosen automatically.\n• Compatible with TM:PE, our mods and 81 Tiles 2. If another mod changes the same part of the game, that part turns itself off.",
                "• Alt+W – Übersichtsfenster: wie lange jeder Teil der Simulation dauert.\n• Optionen → " + N + " – jeder Teil lässt sich abschalten; Threads werden automatisch gewählt.\n• Kompatibel mit TM:PE, unseren Mods und 81 Tiles 2. Ändert ein anderer Mod denselben Teil des Spiels, schaltet sich dieser Teil selbst ab.",
                "• Alt+W – ventana de resumen: cuánto tarda cada parte de la simulación.\n• Opciones → " + N + ": cada parte se puede desactivar; los hilos se eligen automáticamente.\n• Compatible con TM:PE, nuestros mods y 81 Tiles 2. Si otro mod cambia la misma parte del juego, esa parte se desactiva sola.",
                "• Alt+W – fenêtre d'aperçu : durée de chaque partie de la simulation.\n• Options → " + N + " – chaque partie peut être désactivée ; les threads sont choisis automatiquement.\n• Compatible avec TM:PE, nos mods et 81 Tiles 2. Si un autre mod modifie la même partie du jeu, cette partie se désactive seule.",
                "• Alt+W – 개요 창: 시뮬레이션 각 부분에 걸리는 시간.\n• 옵션 → " + N + " – 모든 부분을 끌 수 있습니다. 스레드 수는 자동으로 정해집니다.\n• TM:PE, 저희 모드, 81 Tiles 2와 호환됩니다. 다른 모드가 같은 부분을 바꾸면 그 부분은 자동으로 꺼집니다.",
                "• Alt+W – janela de visão geral: quanto tempo leva cada parte da simulação.\n• Opções → " + N + " – cada parte pode ser desligada; as threads são escolhidas automaticamente.\n• Compatível com TM:PE, nossos mods e 81 Tiles 2. Se outro mod muda a mesma parte do jogo, essa parte desliga sozinha.",
                "• Alt+W – окно обзора: сколько времени занимает каждая часть симуляции.\n• Настройки → " + N + " – каждую часть можно выключить; потоки выбираются автоматически.\n• Совместим с TM:PE, нашими модами и 81 Tiles 2. Если другой мод меняет ту же часть игры, эта часть отключается сама.",
                "• Alt+W – 概览窗口：模拟各部分耗时。\n• 选项 → " + N + "——每个部分都可关闭；线程数自动选择。\n• 兼容 TM:PE、我们的模组和 81 Tiles 2。如果其他模组修改了游戏的同一部分，该部分会自动关闭。");

            // Wspólne okno powitalne (TekstyOkna).
            D(d, "Welcome to {0}!", "Willkommen bei {0}!", "¡Bienvenido a {0}!", "Bienvenue dans {0} !", "{0}에 오신 것을 환영합니다!", "Bem-vindo ao {0}!", "Добро пожаловать в {0}!", "欢迎使用 {0}！");
            D(d, "{0} – updated to {1}", "{0} – aktualisiert auf {1}", "{0}: actualizado a {1}", "{0} – mis à jour en {1}", "{0} – {1}(으)로 업데이트됨", "{0} – atualizado para {1}", "{0} – обновлено до {1}", "{0} 已更新到 {1}");
            D(d, "Welcome to NerdTV mods!", "Willkommen bei den NerdTV-Mods!", "¡Bienvenido a los mods de NerdTV!", "Bienvenue dans les mods NerdTV !", "NerdTV 모드에 오신 것을 환영합니다!", "Bem-vindo aos mods da NerdTV!", "Добро пожаловать в моды NerdTV!", "欢迎使用 NerdTV 模组！");
            D(d, "NerdTV mods – what's new", "NerdTV-Mods – was ist neu", "Mods de NerdTV: novedades", "Mods NerdTV – nouveautés", "NerdTV 모드 – 새로운 점", "Mods da NerdTV – novidades", "Моды NerdTV – что нового", "NerdTV 模组——更新内容");
            D(d, "What's new:", "Neu:", "Novedades:", "Nouveautés :", "새로운 점:", "Novidades:", "Что нового:", "更新内容：");
            D(d, "New", "Neu", "Nuevo", "Nouveau", "신규", "Novo", "Новый", "新");
            D(d, "Remind me later", "Später erinnern", "Recordármelo más tarde", "Me le rappeler plus tard", "나중에 알림", "Lembrar depois", "Напомнить позже", "稍后提醒");
            D(d, "Don't show again", "Nicht mehr anzeigen", "No volver a mostrar", "Ne plus afficher", "다시 보지 않기", "Não mostrar novamente", "Больше не показывать", "不再显示");
            // 1.3.3 – co nowego
            D(d, "• Works at full speed with our mod Steady Taxes 1.1.0 (district taxes).\n• What happened: with that mod, factories were calculated one at a time instead of on many cores.\n• Why: this mod did not know its code yet, so to be safe it did not run it on several threads at once.\n• Now: we checked that code, and factories run in parallel again.\n• No Steady Taxes? Nothing changes for you.",
                "• Läuft mit unserer Mod Steady Taxes 1.1.0 (Bezirkssteuern) in voller Geschwindigkeit.\n• Was war: Mit dieser Mod wurden Fabriken nacheinander statt auf vielen Kernen berechnet.\n• Warum: Diese Mod kannte deren Code noch nicht und ließ ihn sicherheitshalber nicht auf mehreren Threads gleichzeitig laufen.\n• Jetzt: Wir haben den Code geprüft, Fabriken laufen wieder parallel.\n• Kein Steady Taxes? Für dich ändert sich nichts.",
                "• Funciona a plena velocidad con nuestro mod Steady Taxes 1.1.0 (impuestos por distrito).\n• Qué pasaba: con ese mod, las fábricas se calculaban una a una en vez de en varios núcleos.\n• Por qué: este mod aún no conocía su código y, por seguridad, no lo ejecutaba en varios hilos a la vez.\n• Ahora: hemos revisado ese código y las fábricas vuelven a calcularse en paralelo.\n• ¿No usas Steady Taxes? Para ti no cambia nada.",
                "• Fonctionne à pleine vitesse avec notre mod Steady Taxes 1.1.0 (impôts par quartier).\n• Ce qui se passait : avec ce mod, les usines étaient calculées une par une au lieu de l'être sur plusieurs cœurs.\n• Pourquoi : ce mod ne connaissait pas encore son code et, par sécurité, ne l'exécutait pas sur plusieurs threads à la fois.\n• Maintenant : nous avons vérifié ce code et les usines sont de nouveau calculées en parallèle.\n• Pas de Steady Taxes ? Rien ne change pour vous.",
                "• 저희 모드 Steady Taxes 1.1.0(구역별 세금)과 함께 최고 속도로 작동합니다.\n• 문제: 그 모드를 쓰면 공장이 여러 코어가 아니라 하나씩 차례로 계산되었습니다.\n• 원인: 이 모드가 아직 그 코드를 알지 못해 안전을 위해 여러 스레드에서 동시에 실행하지 않았습니다.\n• 현재: 해당 코드를 확인했으며 공장이 다시 병렬로 계산됩니다.\n• Steady Taxes를 쓰지 않으신가요? 달라지는 것은 없습니다.",
                "• Funciona em velocidade máxima com nosso mod Steady Taxes 1.1.0 (impostos por distrito).\n• O que acontecia: com esse mod, as fábricas eram calculadas uma de cada vez, e não em vários núcleos.\n• Por quê: este mod ainda não conhecia o código dele e, por segurança, não o executava em várias threads ao mesmo tempo.\n• Agora: verificamos esse código e as fábricas voltaram a ser calculadas em paralelo.\n• Não usa o Steady Taxes? Nada muda para você.",
                "• Полная скорость с нашим модом Steady Taxes 1.1.0 (налоги по районам).\n• Что было: с этим модом фабрики рассчитывались по одной, а не на многих ядрах.\n• Почему: мод ещё не знал этот код и на всякий случай не запускал его в нескольких потоках сразу.\n• Теперь: мы проверили этот код, и фабрики снова рассчитываются параллельно.\n• Нет Steady Taxes? Для вас ничего не меняется.",
                "• 与我们的模组 Steady Taxes 1.1.0（区域税）一起使用时可全速运行。\n• 之前的问题：使用该模组时，工厂是逐个计算的，而不是在多个核心上计算。\n• 原因：本模组当时还不认识它的代码，为安全起见没有让它同时在多个线程上运行。\n• 现在：我们检查了这段代码，工厂恢复并行计算。\n• 没有使用 Steady Taxes？对你没有任何变化。");
            return d;
        }
    }
}
