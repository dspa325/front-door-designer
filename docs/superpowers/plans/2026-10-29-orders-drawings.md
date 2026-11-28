# Заказы и чертёж К — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** карточка заказа по заявке (форма, позиции, хранение в папке заказа) и программное создание чертежа К (коробка)
в SolidWorks по каждой позиции с выгрузкой PDF и DXF.

**Architecture:** чистая модель заказа (`Model/Orders/*`) — карточка, позиции, правило имён, перевод позиции в
`DoorConfiguration`; всё покрыто unit-тестами. SolidWorks-часть — новый метод `SolidWorksService.CreateFrameDrawingAsync`
(чертёж из сборки рамы, штамп, отсоединённое сохранение, PDF/DXF). Оркестрация — `OrderRunner` в ViewModels:
позиция → конфигурация → существующий `ApplyAsync` → чертёж; в конце модель возвращается к исходной конфигурации.
Интерфейс — панель заказа в разделе «Чертежи по заказам» файлового менеджера.

**Tech Stack:** C# / .NET 10 WPF, xUnit, SolidWorks 2025 COM (позднее связывание, хелперы `Call/Get/Set` в `SolidWorksService`).

**Spec:** `docs/superpowers/specs/2026-10-29-orders-drawings-design.md`

## Global Constraints

- Папка заказа: `<корень проекта>\Чертежи\<FileLibrary.FolderName(номер)>`, карточка — `order.json` в ней.
- Позиция «960» = дверь 960×2050: `WidthMm = 960`, `HeightMm = 2050` (высота по умолчанию 2050, в позиции её можно изменить).
- Тип по «Металлическая конструкция двери»: текст содержит «короб 63» или «63» → `2-ПК-63-мм`; «короб 100» → `2-ПК-100-мм`
  — **«тип ещё не построен»**, чертежи не делаются, заказ сохраняется.
- По умолчанию для 2-ПК-63-мм: порог 43 мм, полотно 55 мм.
- Имя чертежа: `К<NN> <ширина>.<высота> (К-<проём ш>.<проём в>) S<серия>к(<полотно>) <R|L> <модель> (под пол. <полотно ш>.<полотно в>) <петли>П - <номер>.<год2>`;
  `NN` — следующий свободный номер К в папке заказа (01, 02…).
- Итог — PDF и DXF (весь лист); `.SLDDRW` сохраняется **отсоединённым** (`swSaveAsOptions_DetachedDrawing`).
- Файлы заказа не перезаписываются: занятое имя → следующий номер К.
- Никогда не сохранять и не менять документы из `\Фурнітура\` и `D:\XB\` (S100).
- После прогона заказа модель возвращается к конфигурации, что была в приложении до запуска (через тот же `ApplyAsync`).
- Без модальных окон SolidWorks; все вызовы — через `SolidWorksService.Run`.
- Отверстий под замки в модели нет — чертёж К первой версии без них.
- Проект — не git-репозиторий: вместо коммита в конце задачи — полный прогон тестов
  `dotnet test tests/FrontDoorDesigner.Tests "-p:ArtifactsPath=$LOCALAPPDATA\FrontDoorDesigner\artifacts-test"` (запущенное приложение держит основной exe).

## Review Focus

- Старый `order.json` (только Number/Customer/Created, создан файловым менеджером) должен читаться как карточка без позиций. → тест в Task 1.
- Сторона в позиции пишется по-разному: «Левая», «левая», «Л», «L», «Правая», «R». → тест в Task 1.
- Повторное формирование чертежей того же заказа даёт К03, К04…, а не перезапись К01. → тест в Task 2.
- Позиция с типом 2-ПК-100 или нулевым количеством не уходит в SolidWorks, а получает понятную причину. → тест в Task 3.
- Сбой SolidWorks посреди прогона: модель всё равно возвращается к исходной конфигурации, в журнале — что успело выйти. → тест в Task 5.

---

### Task 1: Карточка заказа и её хранение

**Files:**
- Create: `src/FrontDoorDesigner/Model/Orders/OrderCard.cs`
- Modify: `src/FrontDoorDesigner/Model/FileLibrary.cs` (`CreateOrder` пишет карточку через `OrderCardStore`)
- Test: `tests/FrontDoorDesigner.Tests/OrderCardTests.cs`

**Interfaces:**
- Produces:
  - `enum OrderSide { Left, Right }`
  - `sealed record OrderPosition(int WidthMm, int HeightMm, OrderSide Side, int Quantity)`
  - `sealed record OrderCard` — `string Number, Customer, Model, PatternOuter, PatternInner, Construction, PostMetal, LeafMetal, Powder, Hinges, Note;`
    `DateTime Created; DateTime? ProductionDate, ReadyDate; IReadOnlyList<OrderPosition> Positions; IReadOnlyDictionary<string,string> Extra`
    (остальные строки заявки: утеплитель, уплотнители, замки… — ключ = подпись строки).
  - `static class OrderCardStore { const string FileName = "order.json"; OrderCard Read(string folder); void Write(string folder, OrderCard card); }`
  - `static OrderSide? OrderSides.Parse(string text)`
  - `FileLibrary.Orders` продолжает возвращать `OrderInfo` (читает через `OrderCardStore`).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Card_round_trips_with_positions()      // Write → Read: Number "389", Customer "ГАРМОНІЯ", Model "ПК-589",
                                                           // Positions [(960,2050,Left,108),(960,2050,Right,99)], Extra["Ручка"]="SAP 215 Cuadro BLACK"
[Fact] public void Old_card_without_positions_reads()      // файл {"Number":"1","Customer":"","Created":"2026-01-01T00:00:00"} → Positions пусто, Model ""
[Theory]
[InlineData("Левая", OrderSide.Left)] [InlineData("левая", OrderSide.Left)] [InlineData("Л", OrderSide.Left)] [InlineData("L", OrderSide.Left)]
[InlineData("Правая", OrderSide.Right)] [InlineData("R", OrderSide.Right)]
public void Side_is_parsed(string text, OrderSide side)    // Assert.Equal(side, OrderSides.Parse(text))
[Fact] public void Unknown_side_is_null()                  // OrderSides.Parse("двустворчатая") == null
[Fact] public void Total_is_sum_of_positions()             // card.Total == 207
```

- [ ] **Step 2: Run** `dotnet test … --filter OrderCardTests` — Expected: FAIL (типы не определены).
- [ ] **Step 3: Implement** записи и `OrderCardStore` на `System.Text.Json` (`JsonSerializerOptions { WriteIndented = true }`, неизвестные поля игнорируются, отсутствующие — значения по умолчанию); `OrderCard.Total => Positions.Sum(p => p.Quantity)`. `FileLibrary.CreateOrder` пишет `new OrderCard { Number, Customer, Created }` через `OrderCardStore.Write`; `ReadOrder` читает через `OrderCardStore.Read`.
- [ ] **Step 4: Run** `--filter "OrderCardTests|FileLibraryTests"` — Expected: PASS.
- [ ] **Step 5: Checkpoint** — полный прогон тестов, все зелёные.

### Task 2: Имя чертежа К и свободный номер

**Files:**
- Create: `src/FrontDoorDesigner/Model/Orders/DrawingName.cs`
- Test: `tests/FrontDoorDesigner.Tests/DrawingNameTests.cs`

**Interfaces:**
- Consumes: `OrderCard`, `OrderPosition` (Task 1).
- Produces:
  - `sealed record FrameSizes(int OpeningWidth, int OpeningHeight, int LeafWidth, int LeafHeight)` — размеры из модели после перестройки.
  - `static string DrawingName.Frame(int number, OrderCard card, OrderPosition position, FrameSizes sizes, int series, int leafMm)`
  - `static int DrawingName.NextFrameNumber(string orderFolder)` — 1 + наибольший `К<NN>` среди файлов папки (любых расширений).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Frame_name_follows_the_rule()
// number 1, card { Number "389", Model "ПК-589", Created 2026-08-11, Hinges "… 2 шт" → петли 2 }, position (960,2050,Left,108),
// sizes (912,1982,920,2080), series 63, leaf 55
// == "К01 960.2050 (К-912.1982) S63к(55) L ПК-589 (под пол. 920.2080) 2П - 389.26"
[Fact] public void Next_number_skips_existing_files()      // в папке "К01 ….pdf", "К01 ….dxf", "К02 ….SLDDRW" → 3
[Fact] public void Next_number_in_empty_folder_is_one()
[Fact] public void Name_has_no_invalid_file_chars()        // Model "ПК/589" → '/' заменён на '-'
```

- [ ] **Step 2: Run** `--filter DrawingNameTests` — FAIL.
- [ ] **Step 3: Implement**: количество петель — первое число перед «шт» в `card.Hinges`, иначе 2; год — `card.Created.Year % 100`; запрещённые символы — через `FileLibrary.FolderName`.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Checkpoint** — полный прогон.

### Task 3: Позиция → конфигурация двери

**Files:**
- Create: `src/FrontDoorDesigner/Model/Orders/OrderPlan.cs`
- Test: `tests/FrontDoorDesigner.Tests/OrderPlanTests.cs`

**Interfaces:**
- Consumes: `OrderCard`, `OrderPosition` (Task 1); `DoorConfiguration`, `FrameConstruction`, `HingeSide`.
- Produces:
  - `sealed record PlannedPosition(OrderPosition Position, DoorConfiguration? Configuration, string? Skip)` — `Skip` = причина, если не делаем.
  - `static string? OrderPlan.DoorTypeOf(string construction)` → `"2-ПК-63-мм"`, `"2-ПК-100-мм"` или null.
  - `static IReadOnlyList<PlannedPosition> OrderPlan.Plan(OrderCard card, DoorConfiguration current)`
  - `const string OrderPlan.BuiltType = "2-ПК-63-мм"`

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Position_sets_size_side_and_metal()
// card { Construction "2 притв … короб 63", PostMetal "1,2", Powder "9005 мат.муар", Hinges "… 2 шт" }, position (960,2050,Left,108)
// → Configuration.WidthMm 960, HeightMm 2050, Hinge Left, HingeCount 2, FrameSpec.PostMetalMm 1.2,
//   FrameSpec.FrameColor "9005", FrameSpec.LeafColor "9005", FrameSpec.SillHeight 43; остальное — как в current
[Fact] public void Type_100_is_not_built_yet()           // Construction "2 притв МДФ/МДФ короб 100" → Skip == "тип 2-ПК-100-мм ещё не построен", Configuration null
[Fact] public void Zero_quantity_is_skipped()            // Quantity 0 → Skip "количество 0"
[Fact] public void Unknown_powder_keeps_current_color()  // Powder "" → FrameColor как в current
[Fact] public void Metal_with_comma_or_dot_parses()      // "1,2" и "1.2" → 1.2
```

- [ ] **Step 2: Run** `--filter OrderPlanTests` — FAIL.
- [ ] **Step 3: Implement**: цвет — первые 4 цифры в `Powder`, если такой RAL есть в `PowderColors`; металл — первое число в `PostMetal`.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Checkpoint** — полный прогон.

### Task 4: Чертёж К в SolidWorks

**Files:**
- Create: `src/FrontDoorDesigner/Services/FrameDrawing.cs` (запросы/результат и раскладка видов — чистый код)
- Modify: `src/FrontDoorDesigner/Services/SolidWorksService.cs` (метод `CreateFrameDrawingAsync`)
- Test: `tests/FrontDoorDesigner.Tests/FrameDrawingTests.cs`

**Interfaces:**
- Consumes: `FrameSizes` (Task 2).
- Produces:
  - `sealed record FrameDrawingRequest(string FolderPath, string BaseName, string Title, string Subtitle, string Stamp, string Notes)`
  - `sealed record FrameDrawingResult(string Drawing, string Pdf, string Dxf, FrameSizes Sizes)`
  - `static FrameDrawingRequest FrameDrawing.Request(OrderCard card, OrderPosition position, FrameSizes sizes, string folder, int number)` — тексты штампа по образцу К70:
    `Title = "Основні деталі дверного блоку {W}×{H}"`, `Subtitle = "Коробка {ow}×{oh} S63, {права|ліва}, {модель} під полотно {lw}×{lh}"`,
    `Stamp = "Зам. №{номер} · {MM}.{yyyy} · Модель – {модель} · {кол-во} шт. – {R|L}"`, `Notes` — профиль 63 мм, толщина металла, петли.
  - `Task<FrameSizes> SolidWorksService.ReadFrameSizesAsync()` — проём и полотно из текущей модели (`FrameDimensions` уже читает размеры рамы).
  - `Task<FrameDrawingResult> SolidWorksService.CreateFrameDrawingAsync(FrameDrawingRequest request)`.

- [ ] **Step 1: Write the failing tests** (чистая часть)

```csharp
[Fact] public void Request_texts_follow_sample_K70()   // позиция (960,2050,Right,99), sizes (912,1982,920,2080), заказ 389/ПК-589 →
                                                       // Title "Основні деталі дверного блоку 960×2050", Subtitle содержит "права", Stamp содержит "99 шт. – R"
[Fact] public void Left_position_says_liva()           // Side Left → Subtitle содержит "ліва", Stamp "– L"
```

- [ ] **Step 2: Run** `--filter FrameDrawingTests` — FAIL.
- [ ] **Step 3: Spike в scratch-инструменте** (`swtype5`, режим `drawk`), на копии в `C:\Temp`: новый чертёж из шаблона по умолчанию (`GetUserPreferenceStringValue(swDefaultTemplateDrawing)`, лист A4 вертикально),
  виды: схема коробки — сборка `Рама-63-мм` вид спереди; стойки замкова и петлева — вид снизу и спереди; поперечки верхняя и нижняя; профиль стойки — разрез;
  размеры — `InsertModelAnnotations3` + габаритные; штамп и тексты — заметки. Сохранить `.SLDDRW` с `swSaveAsOptions_DetachedDrawing`, затем PDF и DXF через `SaveAs` с расширением, закрыть чертёж без сохранения модели.
  Показать пользователю PDF и сравнить с К70.
- [ ] **Step 4: Implement** `FrameDrawing.Request` и перенести проверенный код спайка в `CreateFrameDrawingAsync` (внутри `Run`, без диалогов; модель не сохранять).
- [ ] **Step 5: Run** тесты — PASS; ручная проверка: чертёж, PDF, DXF в `C:\Temp\fdd-drawk\`, PDF открыт и сверен с К70.
- [ ] **Step 6: Checkpoint** — полный прогон.

### Task 5: Прогон заказа

**Files:**
- Create: `src/FrontDoorDesigner/ViewModels/OrderRunner.cs`
- Modify: `src/FrontDoorDesigner/ViewModels/MainViewModel.cs` (метод `internal Task ApplyConfigurationAsync(DoorConfiguration config)` — `Config = config; await ApplyAsync();`)
- Test: `tests/FrontDoorDesigner.Tests/OrderRunnerTests.cs`

**Interfaces:**
- Consumes: `OrderPlan.Plan` (Task 3), `DrawingName` (Task 2), `FrameDrawing.Request`, `CreateFrameDrawingAsync`, `ReadFrameSizesAsync` (Task 4).
- Produces:
  - `interface IOrderTarget { DoorConfiguration Current { get; } Task ApplyAsync(DoorConfiguration config); Task<FrameSizes> ReadSizesAsync(); Task<FrameDrawingResult> DrawAsync(FrameDrawingRequest request); }`
  - `sealed record OrderRunResult(IReadOnlyList<FrameDrawingResult> Done, IReadOnlyList<(OrderPosition Position, string Reason)> Skipped, string? Error)`
  - `static Task<OrderRunResult> OrderRunner.RunAsync(OrderCard card, string orderFolder, IOrderTarget target, IProgress<string> log)`

- [ ] **Step 1: Write the failing tests** (поддельная цель в тесте)

```csharp
[Fact] public void Each_position_gets_its_own_drawing()     // 2 позиции → ApplyAsync(×2 позиции + 1 возврат), DrawAsync ×2, номера К01, К02
[Fact] public void Original_configuration_is_restored()     // последний ApplyAsync — исходная конфигурация
[Fact] public void Failure_mid_run_still_restores()         // DrawAsync второй позиции бросает → Error заполнен, Done 1, последний ApplyAsync — исходная
[Fact] public void Type_100_order_draws_nothing()           // Skipped 2, ApplyAsync не вызывался
```

- [ ] **Step 2: Run** `--filter OrderRunnerTests` — FAIL.
- [ ] **Step 3: Implement** `RunAsync` (try/finally с возвратом конфигурации; номер — `DrawingName.NextFrameNumber` перед каждой позицией) и адаптер `IOrderTarget` над `MainViewModel` + `SolidWorksService`.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Checkpoint** — полный прогон.

### Task 6: Панель заказа в файловом менеджере

**Files:**
- Create: `src/FrontDoorDesigner/ViewModels/OrderEditorViewModel.cs`, `src/FrontDoorDesigner/Views/OrderEditorView.xaml` (+ класс в `Views/StepViews.cs`)
- Modify: `ViewModels/FileManagerViewModel.cs` (свойство `Order` для выбранного заказа), `Views/FileManagerView.xaml` (в разделе «Чертежи по заказам» над карточками файлов — панель заказа, сворачиваемая)

**Interfaces:**
- Consumes: `OrderCardStore` (Task 1), `OrderRunner` (Task 5).
- Produces: `OrderEditorViewModel(OrderCard card, string folder, Func<OrderCard, Task> run)` с `SaveCommand`, `AddPositionCommand`, `RemovePositionCommand`, `RunCommand` («СФОРМИРОВАТЬ ЧЕРТЕЖИ К»), полями заявки (номер, клиент, даты, модель, рисунок N/V, металлическая конструкция, металл короб/полотно, порошок, петли, примечание, прочие строки — список «подпись: значение»), таблицей позиций (ширина, высота, сторона, количество) и строкой «Итого дверей».

- [ ] **Step 1: Implement** VM и вид; сохранение — `OrderCardStore.Write`; после прогона — перечитать файлы заказа.
- [ ] **Step 2: Build** `dotnet build src/FrontDoorDesigner` — 0 ошибок.
- [ ] **Step 3: Проверка в приложении** (закрыть кнопкой «Закрыть», пересобрать, запустить): создать заказ 389 / ГАРМОНІЯ, ПК-589, «2 притв МДФ/МДФ короб 63», 1,2 / 0,7, 9005, позиции 960 Левая 108 и 960 Правая 99; сохранить; переоткрыть — поля на месте;
  «СФОРМИРОВАТЬ ЧЕРТЕЖИ К» → в папке заказа К01 (L) и К02 (R): SLDDRW, PDF, DXF; модель в SolidWorks вернулась к прежней ширине; снимки показать пользователю.
- [ ] **Step 4: Checkpoint** — полный прогон тестов; заметка в `_session/README.md`.

## Не в этом плане

Загрузка из xlsx (ждём 389.xlsx), чертежи М и П, тип 2-ПК-100-мм, отверстия под замки, файлы ЧПУ и раскрой.
