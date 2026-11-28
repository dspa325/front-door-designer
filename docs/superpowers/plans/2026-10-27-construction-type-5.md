# Тип конструкции «Тип 5» — план реализации

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Новый шаг «КОНСТРУКЦИЯ»: толщина металла и краски стоек и порогов, высота порога, материал порога, порошковый цвет рамы и полотна. Всё это пишется в модель SolidWorks через существующий путь перестройки и автосохранения.

**Architecture:** Чистая модель (`FrameConstruction`) превращается в план записи (`ConstructionPlan` → `ConstructionWrite`): толщины листа по конфигурациям, конфигурации компонентов порога, внешние виды. `SolidWorksService.ApplyFrameAsync` получает этот план и выполняет его в той же операции, что и размеры рамы: одна перестройка снизу вверх, одно автосохранение. Внешние виды — свои `.p2m`, собранные из стандартного «dark powdercoat» SolidWorks. Изометрии в шаге — PNG, заранее отрисованные из модели (как в макете).

**Tech Stack:** .NET 10, WPF, xUnit; SolidWorks 2025 через позднее связывание COM (`Type.InvokeMember`).

**Spec:** `docs/superpowers/specs/2026-10-27-construction-type-5-design.md`

## Global Constraints

- COM только через `Get`/`Set`/`Call` (`Type.InvokeMember`); без `dynamic` и DISPID.
- Подавление и конфигурации компонентов — из контекста сборки-родителя, найденной как в `ApplyFrameAsync` (`ComponentIn`).
- Никогда не сохранять и не менять библиотеки: всё вне папки верхней сборки и всё в `\Фурнітура\` (`SolidWorksService.IsProjectDocument`).
- Не выводить окно SolidWorks на передний план; работа с рабочей моделью — только через приложение после одобрения пользователем (Task 2 работает на копиях).
- Профиль 63 — единственный с правилами; для других профилей `ConstructionPlan.For` возвращает пустой план.
- Толщина листа = металл + краска; нержавейка — только порог, без краски.
- По умолчанию: металл 1,0 мм, краска 0,25 мм, порог 43, цвет рамы и полотна RAL 7016. Пишется сразу (1,25 мм) при первой записи.
- Счётчик толщины: шаг 0,1 мм, минимум металла 0,5 мм, минимум краски 0 мм, округление до 0,01.
- Сборка и тесты при запущенном приложении — с `-p:ArtifactsPath=$env:LOCALAPPDATA\FrontDoorDesigner\artifacts-test`.
- Проект не в git: вместо коммита в конце задачи — полный прогон тестов.

## Review Focus

1. **Высота порога меняется, а толщины в окнах разные** (43: 1,0/0,25, 23: 1,5/0) → в SolidWorks каждая конфигурация «Поріг N мм» получает свою толщину, переключение окна не перетирает чужие значения. Тест в Task 3: `Plan_WritesEachSillConfigurationOwnThickness`.
2. **Ввод «1.3», «1,3», «», «abc», «-2» в поле толщины** → запятая и точка принимаются, пустое и мусор возвращают прежнее значение, отрицательное прижимается к минимуму. Тест в Task 1: `Parse_AcceptsCommaAndDot_RejectsGarbage`.
3. **Сторона петель переключена после смены толщины** → включившаяся стойка уже имеет новую толщину (пишем во все 4 файла, погашенная деталь не пропускается). Тест в Task 3: `Plan_WritesAllFourSidePostsAndTop`; в Task 5 — запись в погашенную деталь через её документ, а не через компонент.
4. **Нержавейка выбрана, потом краска 0,4** → порог остаётся без краски и в цвете нержавейки, стойки получают 0,4. Тест в Task 3: `Plan_StainlessSill_IgnoresPaint_UsesStainlessAppearance`.
5. **Старый заказ (JSON с `FrameFinishId`, без `Construction`)** → открывается, цвет рамы — ближайший из шести. Тест в Task 7: `Load_LegacyFrameFinish_MapsToNearestPowderColor`.

---

### Task 1: Модель конструкции и счётчик толщины

**Files:**
- Create: `src/FrontDoorDesigner/Model/FrameConstruction.cs`
- Modify: `src/FrontDoorDesigner/Model/DoorConfiguration.cs` (свойство `Construction`)
- Test: `tests/FrontDoorDesigner.Tests/FrameConstructionTests.cs`

**Interfaces:**
- Produces:
  - `enum SillMaterial { Paint, Stainless }`
  - `enum PowderTexture { Shagreen, Moire, Matte }`
  - `sealed record PowderColor(string Code, string Name, string Hex, PowderTexture Texture)`
  - `static class PowderColors { IReadOnlyList<PowderColor> All; const string StainlessHex = "#b8bdc2"; PowderColor Find(string code); PowderColor Nearest(string hex) }`
  - `sealed record SillSpec(double MetalMm = 1.0, double PaintMm = 0.25)`
  - `sealed record FrameConstruction { double PostMetalMm = 1.0; double PostPaintMm = 0.25; int SillHeight = 43; SillSpec Sill43, Sill33, Sill23 = new(); SillMaterial SillMaterial = Paint; string FrameColor = "7016"; string LeafColor = "7016"; static readonly int[] SillHeights = [43, 33, 23]; SillSpec Sill(int h); FrameConstruction WithSill(int h, SillSpec s); double PostSheetMm; double SillSheetMm(int h) }`
  - `static class Thickness { const double StepMm = 0.1, MinMetalMm = 0.5, MinPaintMm = 0; double Step(double value, double delta, double min); double? Parse(string text) }`
  - `DoorConfiguration.Construction { get; init; } = new();`

Цвета (`All`, в этом порядке): `9005` «матовый муар» `#1b1c1e` Moire; `7016` «серый шагрень» `#383e42` Shagreen; `3590` «медь» `#8c5a3c` Matte; `1409` «серо-бежевый» `#a39b8a` Matte; `7024` «шагрень» `#474b51` Shagreen; `7036` «серый матовый» `#919392` Matte.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Defaults_PostSheetIs125() => Assert.Equal(1.25, new FrameConstruction().PostSheetMm, 3);
[Fact] public void StainlessSill_SheetIsMetalOnly() =>
    Assert.Equal(1.5, new FrameConstruction { SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0.4)).SillSheetMm(23), 3);
[Fact] public void WithSill_ChangesOnlyThatHeight()
{
    var c = new FrameConstruction().WithSill(33, new(2.0, 0.3));
    Assert.Equal(new SillSpec(2.0, 0.3), c.Sill(33));
    Assert.Equal(new SillSpec(), c.Sill(43));
    Assert.Equal(new SillSpec(), c.Sill(23));
}
[Fact] public void Sill_UnknownHeight_Throws() => Assert.Throws<ArgumentOutOfRangeException>(() => new FrameConstruction().Sill(30));
[Theory]
[InlineData(1.0, 0.1, 0.5, 1.1)] [InlineData(0.5, -0.1, 0.5, 0.5)] [InlineData(0.05, -0.1, 0, 0)] [InlineData(0.25, 0.1, 0, 0.35)]
public void Step_AddsAndClamps(double v, double d, double min, double expected) => Assert.Equal(expected, Thickness.Step(v, d, min));   // точное равенство: округление до 0,01
[Theory]
[InlineData("1,3", 1.3)] [InlineData("1.3", 1.3)] [InlineData(" 0,25 ", 0.25)]
[InlineData("", null)] [InlineData("abc", null)]
public void Parse_AcceptsCommaAndDot_RejectsGarbage(string text, double? expected) => Assert.Equal(expected, Thickness.Parse(text));
[Fact] public void PowderColors_SixInUserOrder() => Assert.Equal(new[] { "9005", "7016", "3590", "1409", "7024", "7036" }, PowderColors.All.Select(c => c.Code));
[Fact] public void Nearest_FindsClosestByRgb() => Assert.Equal("9005", PowderColors.Nearest("#141516").Code);
[Fact] public void DoorConfiguration_DefaultConstruction() => Assert.Equal(43, new DoorConfiguration().Construction.SillHeight);
```

- [ ] **Step 2: Run to verify they fail**

Run: `dotnet test tests/FrontDoorDesigner.Tests -p:ArtifactsPath=$env:LOCALAPPDATA\FrontDoorDesigner\artifacts-test --filter FullyQualifiedName~FrameConstructionTests`
Expected: build error — `FrameConstruction` не существует.

- [ ] **Step 3: Implement `Model/FrameConstruction.cs` and add `Construction` to `DoorConfiguration`**

`Step`: `Math.Round(Math.Max(min, value + delta), 2)`. `Parse`: обрезать пробелы, `,` → `.`, `double.TryParse` с `InvariantCulture`; отрицательное значение возвращается как есть (прижимает вызывающий через `Step(v, 0, min)`). `Nearest`: минимальная сумма квадратов разностей RGB.

- [ ] **Step 4: Run tests — PASS, then the full suite — PASS**

Run: `dotnet test tests/FrontDoorDesigner.Tests -p:ArtifactsPath=$env:LOCALAPPDATA\FrontDoorDesigner\artifacts-test`

---

### Task 2: Проверка на копиях деталей (спайк, с пользователем)

Цель — до записи в рабочую модель узнать четыре факта, от которых зависят Task 3 и Task 5. Результат — раздел «Результаты Task 2» в конце этого плана.

**Files:**
- Create: `scratchpad\swtype5\Program.cs` (копия `swpath.csproj`, ссылается на приложение)

- [ ] **Step 1: Копии.** Скопировать во временную папку `C:\Temp\fdd-type5\` под новыми именами: `Стійка замкова права 63 мм.SLDPRT` → `Проба стійка.SLDPRT`, `Поріг 63 мм.SLDPRT` → `Проба поріг.SLDPRT`, `Закривашка.SLDPRT` → `Проба закривашка.SLDPRT`. Открыть каждую `OpenDoc6` без активации (Silent); оригиналы не открывать на запись.
- [ ] **Step 2: Имя размера толщины.** Для каждой копии найти размер толщины листа (полное имя, напр. `D7@Base-Flange`/`Толщина@…`): обойти размеры всех элементов и выбрать тот, что равен `SheetMetalFeatureData.Thickness`. Записать имя для каждой детали.
- [ ] **Step 3: Габарит.** `GetPartBox` до; толщина → 1,25 мм через `SetSystemValue3(0.00125, 2, null)`; `ForceRebuild3(false)`; `GetPartBox` после. Габарит стойки должен остаться 78 × 63,1, порога (каждая конфигурация) — высота × 63. Если меняется: найти компенсацию (направление материала базовой кромки `BaseFlangeFeatureData`/`ReverseThickness` или поправка размеров эскиза профиля) и проверить, что габарит снова прежний. Записать правило.
- [ ] **Step 4: Толщина по конфигурациям.** На `Проба поріг`: 43 → 1,25, 33 → 1,6, 23 → 1,0 через `SetSystemValue3(v, 3 = swSpecifyConfiguration, new[] { "Поріг N мм" })`. Переключить каждую конфигурацию и прочитать толщину. Записать, работает ли запись по конфигурации.
- [ ] **Step 5: Конфигурации порога в сборке.** Только чтение рабочей модели: в `Стійка нижня, поріг.SLDASM` и `Рама 63 мм.SLDASM` прочитать `ReferencedConfiguration` компонентов «Поріг 63 мм», «Закривашка», «Стійка нижня, поріг» и список конфигураций сборки `Стійка нижня, поріг`. Записать, какой компонент в какой сборке переключать (ожидание: `Рама 63 мм` → «Стійка нижня, поріг» = «Поріг N мм», а внутри уже связаны деталь и закривашка).
- [ ] **Step 6: Внешний вид.** Собрать `RAL 7016.p2m` (Task 4 ещё нет — вручную по правилу из Task 4) и назначить копии стойки: `ModelDocExtension.CreateRenderMaterial(path)` → `AddEntity(doc)` → `ModelDocExtension.AddDisplayStateSpecificRenderMaterial(rm, 2 = все состояния отображения, null, out ids)`. Сохранить копию. **Показать пользователю** (он открывает `C:\Temp\fdd-type5\Проба стійка.SLDPRT`) и получить «да»/правки по оттенку и рельефу.
- [ ] **Step 7: Записать результаты** в раздел «Результаты Task 2» ниже: имена размеров толщины, правило габарита, способ записи по конфигурации, компоненты для переключения порога, рабочий вызов внешнего вида.

---

### Task 3: План записи в SolidWorks

**Files:**
- Create: `src/FrontDoorDesigner/Model/ConstructionPlan.cs`
- Test: `tests/FrontDoorDesigner.Tests/ConstructionPlanTests.cs`

**Interfaces:**
- Consumes: `FrameConstruction`, `PowderColors` (Task 1); имена размеров толщины и компонентов порога (Task 2).
- Produces:
  - `sealed record SheetThickness(string Part, string Dimension, double ThicknessMm, string? Configuration)` — `Part` — имя файла детали; `Configuration == null` — во всех конфигурациях.
  - `sealed record ComponentConfiguration(string Assembly, string Component, string Configuration)`
  - `sealed record PartAppearance(string Part, string AppearanceFile)` — внешний вид на уровне детали.
  - `sealed record ComponentAppearance(string Assembly, string Component, string AppearanceFile)` — на уровне компонента в сборке (полотно).
  - `sealed record ConstructionWrite(IReadOnlyList<SheetThickness> Sheets, IReadOnlyList<ComponentConfiguration> Configurations, IReadOnlyList<PartAppearance> Parts, IReadOnlyList<ComponentAppearance> Components) { static ConstructionWrite Empty; }`
  - `static class ConstructionPlan { ConstructionWrite For(int profileMm, FrameConstruction c, string appearanceDir); string AppearanceFile(string appearanceDir, string code) /* "RAL {code}.p2m" */; string StainlessFile(string appearanceDir) /* "Нержавейка.p2m" */ }`

Состав плана для профиля 63:
- Стойки: `Стійка петльова ліва 63 мм.SLDPRT`, `Стійка петльова права 63 мм.SLDPRT`, `Стійка замкова ліва 63 мм.SLDPRT`, `Стійка замкова права 63 мм.SLDPRT`, `Стійка верхня 63 мм.SLDPRT` — `PostSheetMm`, `Configuration = null`, внешний вид `FrameColor`.
- Порог `Поріг 63 мм.SLDPRT`: три записи, по одной на «Поріг 43 мм» / «Поріг 33 мм» / «Поріг 23 мм» с `SillSheetMm(h)`.
- Закривашка `Закривашка.SLDPRT`: «поріг 23 мм» — `SillSheetMm(23)`; «поріг 33-43 мм» — `SillSheetMm(SillHeight)`, если выбран 33 или 43, иначе `SillSheetMm(43)` (*моё решение*: конфигурация общая для двух порогов).
- Порог и закривашка — внешний вид `FrameColor`, при нержавейке — `StainlessFile`.
- Конфигурации — по результатам Task 2 Step 5 (ожидание: `("Рама 63 мм.SLDASM", "Стійка нижня, поріг", $"Поріг {h} мм")`).
- Полотно: `ComponentAppearance("2 ПК 63 мм.SLDASM", "Полотно 63 мм", AppearanceFile(LeafColor))`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Plan_OtherProfile_IsEmpty() => Assert.Same(ConstructionWrite.Empty, ConstructionPlan.For(100, new(), @"D:\p\Внешний вид"));
[Fact] public void Plan_WritesAllFourSidePostsAndTop()
{
    var w = ConstructionPlan.For(63, new FrameConstruction { PostMetalMm = 1.5, PostPaintMm = 0.3 }, @"D:\p\Внешний вид");
    var posts = w.Sheets.Where(s => s.Part.StartsWith("Стійка")).ToList();
    Assert.Equal(5, posts.Count);
    Assert.All(posts, s => { Assert.Equal(1.8, s.ThicknessMm, 3); Assert.Null(s.Configuration); });
}
[Fact] public void Plan_WritesEachSillConfigurationOwnThickness()
{
    var c = new FrameConstruction().WithSill(43, new(1.0, 0.25)).WithSill(33, new(1.2, 0.4)).WithSill(23, new(1.5, 0));
    var sill = ConstructionPlan.For(63, c, "x").Sheets.Where(s => s.Part == "Поріг 63 мм.SLDPRT").ToDictionary(s => s.Configuration!, s => s.ThicknessMm);
    Assert.Equal(1.25, sill["Поріг 43 мм"], 3); Assert.Equal(1.6, sill["Поріг 33 мм"], 3); Assert.Equal(1.5, sill["Поріг 23 мм"], 3);
}
[Theory] [InlineData(43, "Поріг 43 мм")] [InlineData(23, "Поріг 23 мм")]
public void Plan_SwitchesSillConfiguration(int h, string config) =>
    Assert.Contains(ConstructionPlan.For(63, new FrameConstruction { SillHeight = h }, "x").Configurations, x => x.Configuration == config);
[Fact] public void Plan_CoverFollowsSelectedSill()
{
    var c = new FrameConstruction { SillHeight = 33 }.WithSill(33, new(2.0, 0.25));
    var cover = ConstructionPlan.For(63, c, "x").Sheets.Single(s => s.Part == "Закривашка.SLDPRT" && s.Configuration == "поріг 33-43 мм");
    Assert.Equal(2.25, cover.ThicknessMm, 3);
}
[Fact] public void Plan_StainlessSill_IgnoresPaint_UsesStainlessAppearance()
{
    var w = ConstructionPlan.For(63, new FrameConstruction { SillMaterial = SillMaterial.Stainless, PostPaintMm = 0.4 }, @"D:\p\В");
    Assert.All(w.Sheets.Where(s => s.Part == "Поріг 63 мм.SLDPRT"), s => Assert.Equal(1.0, s.ThicknessMm, 3));
    Assert.Equal(@"D:\p\В\Нержавейка.p2m", w.Parts.Single(p => p.Part == "Поріг 63 мм.SLDPRT").AppearanceFile);
    Assert.Equal(@"D:\p\В\RAL 7016.p2m", w.Parts.Single(p => p.Part == "Стійка верхня 63 мм.SLDPRT").AppearanceFile);
    Assert.All(w.Sheets.Where(s => s.Part.StartsWith("Стійка")), s => Assert.Equal(1.4, s.ThicknessMm, 3));
}
[Fact] public void Plan_LeafColorOnLeafComponent() =>
    Assert.Equal(@"x\RAL 9005.p2m", ConstructionPlan.For(63, new FrameConstruction { LeafColor = "9005" }, "x").Components.Single().AppearanceFile);
```

- [ ] **Step 2: Run to verify they fail** — `--filter FullyQualifiedName~ConstructionPlanTests`, expected: build error.
- [ ] **Step 3: Implement `Model/ConstructionPlan.cs`** — имена размеров толщины и компоненты порога — константы из «Результатов Task 2».
- [ ] **Step 4: Run tests — PASS, full suite — PASS.**

---

### Task 4: Файлы внешнего вида порошковой краски

**Files:**
- Create: `src/FrontDoorDesigner/Services/PowderAppearance.cs`
- Test: `tests/FrontDoorDesigner.Tests/PowderAppearanceTests.cs`

**Interfaces:**
- Consumes: `PowderColor`, `PowderTexture`, `ConstructionPlan.AppearanceFile/StainlessFile`.
- Produces: `static class PowderAppearance { string Build(string template, PowderColor color); int EnsureFiles(string appearanceDir, string swInstallDir) /* сколько файлов создано */ }`

Правило `Build` по шаблону `{swInstallDir}\data\graphics\Materials\painted\powder coat\dark powdercoat.p2m`:
- `"col1"` ← RGB цвета, доли 0–1 с 6 знаками (`#383e42` → `0.219608 0.243137 0.258824`).
- Строку `color texture "color_texname" …` убрать (иначе текстура перекрывает цвет).
- Shagreen: `"bumpStrength" 0.001` (как в шаблоне). Moire: `"bumpStrength" 0.003`. Matte: убрать строки `"bumpTexture"` и `color texture "bump_file_texture"`, `"bumpStrength" 0`.
- `"roughness" 0.92` для всех; `"sw_shader"` не менять.

`EnsureFiles`: создаёт папку, пишет `RAL {code}.p2m` для шести цветов и копирует `metal\steel\satin finish stainless steel.p2m` в `Нержавейка.p2m`. **Существующие файлы не перезаписывает** (пользователь мог поправить оттенок). Если по итогам Task 2 Step 6 пользователь попросил поправки — внести их в это правило.

- [ ] **Step 1: Write the failing tests** — шаблон-строка в тесте (фрагмент реального файла: строки `"bumpStrength" 0.001`, `"bumpTexture" "…"`, `color texture "bump_file_texture" "…"`, `color texture "color_texname" "…"`, `"col1" 0.192157 0.203922 0.203922`, `"roughness" 0.92`):

```csharp
[Fact] public void Build_SetsColorAndDropsColorTexture()
{
    var p2m = PowderAppearance.Build(Template, PowderColors.Find("7016"));
    Assert.Contains("\"col1\" 0.219608 0.243137 0.258824", p2m);
    Assert.DoesNotContain("color_texname", p2m);
    Assert.Contains("\"bumpStrength\" 0.001", p2m);
}
[Fact] public void Build_Moire_StrongerBump() => Assert.Contains("\"bumpStrength\" 0.003", PowderAppearance.Build(Template, PowderColors.Find("9005")));
[Fact] public void Build_Matte_NoBump()
{
    var p2m = PowderAppearance.Build(Template, PowderColors.Find("7036"));
    Assert.DoesNotContain("bump_file_texture", p2m); Assert.DoesNotContain("\"bumpTexture\"", p2m); Assert.Contains("\"bumpStrength\" 0", p2m);
}
[Fact] public void EnsureFiles_DoesNotOverwriteExisting()   // временная папка: фальшивый swInstallDir с шаблоном и нержавейкой
{
    File.WriteAllText(Path.Combine(dir, "RAL 7016.p2m"), "свой");
    Assert.Equal(6, PowderAppearance.EnsureFiles(dir, fakeSw));
    Assert.Equal("свой", File.ReadAllText(Path.Combine(dir, "RAL 7016.p2m")));
}
```

- [ ] **Step 2: Run to verify they fail** — `--filter FullyQualifiedName~PowderAppearanceTests`.
- [ ] **Step 3: Implement `Services/PowderAppearance.cs`** — построчная обработка текста шаблона.
- [ ] **Step 4: Run tests — PASS, full suite — PASS.**

---

### Task 5: Запись конструкции в SolidWorks

**Files:**
- Modify: `src/FrontDoorDesigner/Services/SolidWorksService.cs` (`ApplyFrameAsync`, новый `GetInstallDirAsync`)

**Interfaces:**
- Consumes: `ConstructionWrite` (Task 3), `PowderAppearance.EnsureFiles` (Task 4), результаты Task 2.
- Produces:
  - `ApplyFrameAsync(string topDocument, IReadOnlyList<ComponentSwitch> switches, IReadOnlyList<FrameDimension> dimensions, IReadOnlyList<ComponentSwitch>? afterSide = null, ConstructionWrite? construction = null)` — тот же `SwDimensionResult`; изменения конструкции считаются в `Changed`/`Unchanged`, ненайденное — в `Missing`, этап «конструкция N мс» добавляется в `Stages`.
  - `Task<string> GetInstallDirAsync()` — `Path.GetDirectoryName(Call(app, "GetExecutablePath"))`.

Порядок внутри операции: переключения стороны → **конфигурации порога** → размеры рамы → **толщины** → **внешние виды** → общая перестройка `RebuildPlan` → автосохранение. Правила:
- Конфигурация: `ComponentIn(Assembly, Component)`; если `ReferencedConfiguration` уже равна — `Unchanged`; иначе `Set(component, "ReferencedConfiguration", …)`, родитель — в `changedPaths`.
- Толщина: документ детали — по файлу (`ByFile(Part)`), **не через компонент**, чтобы записать и погашенную сторону. Если документ не загружен (погашенная деталь может не быть в памяти) — открыть его `OpenDoc6` тихо (Silent, без активации), записать, сохранить `Save3(1)` и закрыть `CloseDoc`. Текущее значение сравнивается до записи (`< 0.001 мм` → `Unchanged`). Запись по конфигурации — способом из Task 2 Step 4; компенсация габарита — правилом из Task 2 Step 3.
- Внешний вид детали: не назначать, если у детали уже стоит внешний вид с тем же файлом (сравнить `GetRenderMaterials2`/путь) — иначе каждый Live Sync помечает документ изменённым. Иначе удалить прежний внешний вид уровня детали и назначить новый вызовом из Task 2 Step 6.
- Внешний вид компонента полотна: в `2 ПК 63 мм.SLDASM` на компонент «Полотно 63 мм», тем же сравнением.
- Все пути для записи проходят `IsProjectDocument`; библиотечный документ → `Missing` с пометкой «библиотека», без записи.

- [ ] **Step 1: Implement** по правилам выше.
- [ ] **Step 2: Build and full suite — PASS** (`dotnet build src\FrontDoorDesigner -p:ArtifactsPath=…artifacts-test`, затем тесты).
- [ ] **Step 3: Scratch-проверка на рабочей модели — только с разрешения пользователя.** Спросить пользователя; после «да»: `scratchpad\swtype5` вызывает `ApplyFrameAsync` с `ConstructionPlan.For(63, new FrameConstruction(), …)` и пустыми размерами. Ожидается: `Missing` пуст, сохранены только проектные документы, `GetPartBox` стоек = 78 × 63,1, порог 43 × 63. Второй вызов с тем же планом: `Changed == 0`.

---

### Task 6: Шаг «КОНСТРУКЦИЯ» в приложении

**Files:**
- Create: `src/FrontDoorDesigner/Views/ConstructionStepView.xaml` (+ класс в `Views/StepViews.cs`)
- Create: `src/FrontDoorDesigner/Controls/ThicknessSpinner.cs` (+ стиль в `Themes`)
- Create: `src/FrontDoorDesigner/Assets/Construction/` — PNG изометрий: `post-{color}.png`, `sill{43|33|23}-{color|inox}.png` и `dims.json` (точки размеров), генерирует `scratchpad\swiso` (переписать вывод с `parts.js` на файлы)
- Create: `src/FrontDoorDesigner/Views/IsoPartView.xaml` — картинка + наложенные размеры (Path со стрелками, выносные линии, повёрнутая подпись, выноска «s = …»)
- Modify: `Model/DoorConfiguration.cs` (`WizardStep.Construction` между `Size` и `Finish`), `ViewModels/MainViewModel.cs` (шаг, свойства, запись), `MainWindow.xaml` (`ConstructionStepView` по `StepKind`)

**Interfaces:**
- Consumes: `FrameConstruction`, `Thickness`, `PowderColors` (Task 1); `ConstructionPlan.For` (Task 3); `ApplyFrameAsync(..., construction)` (Task 5); `PowderAppearance.EnsureFiles` (Task 4).
- Produces (MainViewModel): `double PostMetalMm, PostPaintMm`; `int SillHeight`; `ICommand SelectSillCommand(int)`; для каждого окна порога — `SillCard { int Height; double MetalMm; double PaintMm; bool IsSelected; ImageSource Image }` в `IReadOnlyList<SillCard> SillCards`; `bool SillStainless`; `ConstructionZone` (`Frame`/`Leaf`) и `string SelectedPowder`; `string ConstructionSummary`; `bool ConstructionWritable` (профиль 63).
- `ThicknessSpinner : Control` — `double Value` (TwoWay), `double Minimum`, `double Step = 0.1`; поле ввода и ▲▼ справа в одной рамке; ↑/↓ и колесо в фокусе; ввод через `Thickness.Parse`, мусор возвращает прежнее значение.

Тексты шага (`StepInfo`): номер «03», метка «КОНСТРУКЦИЯ», заголовок «ТИП КОНСТРУКЦИИ — ТИП 5». Номера следующих шагов сдвигаются (04 Отделка, 05 Фурнитура, 06 Экспорт). Раскладка — как макет v6: стойка (картинка 520 px + поле металла и краски), три окна порога в ряд с двумя счётчиками в каждом окне (краска слева, металл справа), покраска: вкладки «РАМА» / «ПОЛОТНО», шесть образцов, переключатель материала порога (виден только во вкладке «РАМА»), итог «В SolidWorks уйдёт». Для профиля ≠ 63 — строка «Правила для профиля N мм ещё не заданы — в SolidWorks ничего не пишется».

Запись: любое изменение `Config.Construction` идёт тем же путём, что размеры (`LiveSyncAsync`/`ApplyAsync` → `PushFrameAsync`), передавая `ConstructionPlan.For(_profileMm, Config.Construction, Path.Combine(Path.GetDirectoryName(_typesPath), "Внешний вид"))`. Перед первой записью — `PowderAppearance.EnsureFiles` (папка + `GetInstallDirAsync`). При загрузке типа план отправляется сразу (по умолчанию 1,25 мм — решение пользователя).

Тексты итога и строки отчёта — в модели, чтобы тестировать без WPF: `Model/ConstructionText.cs` — `static class ConstructionText { string Summary(FrameConstruction c); string ReportRow(FrameConstruction c) }`. `ThicknessSpinner` сам ничего не считает — только `Thickness.Step/Parse` (покрыто Task 1).

После записи, где изменились конфигурация порога или внешний вид (`Changed > 0` и план не пуст), сцена перечитывается из SolidWorks — тем же путём, что после смены количества петель.

- [ ] **Step 1: Write the failing tests** в `tests/FrontDoorDesigner.Tests/ConstructionTextTests.cs`

```csharp
[Fact] public void Summary_Defaults() => Assert.Equal(
    "Стойки: RAL 7016 — серый шагрень, лист 1,0 + 0,25 = 1,25 мм, габарит 78 × 63\nПорог 43 мм: RAL 7016, лист 1,0 + 0,25 = 1,25 мм, габарит 43 × 63\nПолотно: RAL 7016 — серый шагрень",
    ConstructionText.Summary(new FrameConstruction()));
[Fact] public void Summary_StainlessSill() => Assert.Contains("Порог 23 мм: нержавеющая сталь, лист 1,5 мм (без покраски), габарит 23 × 63",
    ConstructionText.Summary(new FrameConstruction { SillHeight = 23, SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0.25))));
[Fact] public void ReportRow_Stainless() => Assert.Equal("Тип 5 · стойки 1,25 мм · порог 23 мм нерж. 1,5 мм · рама RAL 7016 · полотно RAL 7016",
    ConstructionText.ReportRow(new FrameConstruction { SillHeight = 23, SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0))));
```

- [ ] **Step 2: Run — FAIL** (`--filter FullyQualifiedName~ConstructionTextTests`).
- [ ] **Step 3: Implement** `ConstructionText`, контрол, шаг, привязки, запись, перечитывание сцены.
- [ ] **Step 4: Run — PASS, full suite — PASS.**
- [ ] **Step 5: Запустить приложение** (остановить → `dotnet build src\FrontDoorDesigner` → запустить `%LOCALAPPDATA%\FrontDoorDesigner\artifacts\bin\FrontDoorDesigner\debug\FrontDoorDesigner.exe`; закрывает пользователь), скриншот шага, сравнить с макетом v6.

---

### Task 7: «Отделка» → Накладки и Наличник; JSON заказа

**Files:**
- Modify: `Model/DoorConfiguration.cs` (`FinishZone { Overlay, Architrave }`; `ArchitraveFinishId = "walnut"`; `LeafFinishId` остаётся — теперь это накладки; `FrameFinishId` убрать), `ViewModels/MainViewModel.cs` (`Zone`, `ZoneLabel`, `SelectedFinish`), `Views/FinishStepView.xaml` (вкладки «НАКЛАДКИ» / «НАЛИЧНИК»), `Services/ExportService.cs` (`Load` с переносом старого цвета рамы, строки отчёта), `Rendering/DoorSceneBuilder.cs` (цвет рамы — `PowderColors.Find(Construction.FrameColor)`)
- Test: `tests/FrontDoorDesigner.Tests/ConstructionExportTests.cs`

**Interfaces:**
- Consumes: `PowderColors.Nearest/Find` (Task 1), `ConstructionText.ReportRow` (Task 6).
- Produces: `static Finish PowderColors.AsFinish(string code)` → `Finish(code, Name, $"RAL {code}", FinishKind.Ral, Hex)` для сцены и отчёта.

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void Load_LegacyFrameFinish_MapsToNearestPowderColor()   // JSON без "Construction", с "FrameFinishId": "ral9005"
    => Assert.Equal("9005", ExportService.Load(legacyPath).Construction.FrameColor);
[Fact] public void SaveLoad_RoundTripsConstruction()
{
    var cfg = new DoorConfiguration { Construction = new FrameConstruction { SillHeight = 23, SillMaterial = SillMaterial.Stainless }.WithSill(23, new(1.5, 0)) };
    ExportService.Save(path, cfg);
    Assert.Equal(cfg.Construction, ExportService.Load(path).Construction);
}
[Fact] public void Report_HasConstructionRow()   // отчёт содержит строку («Конструкция», ConstructionText.ReportRow(cfg.Construction))
```

Процедурная створка в сцене по-прежнему рисуется отделкой накладок (`LeafFinishId`) — накладки закрывают полотно; порошковый цвет полотна виден в сцене модели SolidWorks и в отчёте.

- [ ] **Step 2: Run — FAIL.**
- [ ] **Step 3: Implement.** `Load`: читать `JsonNode`; если нет `Construction`, но есть `FrameFinishId` — `FrameColor = PowderColors.Nearest(Catalog.FindFinish(id).BaseHex).Code`.
- [ ] **Step 4: Run — PASS, full suite — PASS.**

---

### Task 8: Высота порога → высота полотна в сцене

**Files:**
- Modify: `Model/DoorLayout.cs`, `Rendering/DoorSceneBuilder.cs`
- Test: `tests/FrontDoorDesigner.Tests/DoorLayoutTests.cs`

**Interfaces:**
- Produces: `DoorLayout(int width, int height, ConstructionType type, int sillHeightMm = 43)`; `static int LeafGain(int sillHeightMm) => 43 - sillHeightMm`; `LeafHeight` = прежнее значение + `LeafGain`.

*Допущение из спецификации (проверить с пользователем на запуске):* полотно выше на столько, на сколько порог ниже 43. В SolidWorks полотно сейчас — пустая сборка `Полотно 63 мм.SLDASM`, поэтому высота полотна в SolidWorks не пишется.

- [ ] **Step 1: Write the failing tests**

```csharp
[Theory] [InlineData(43, 0)] [InlineData(33, 10)] [InlineData(23, 20)]
public void LeafHeight_GrowsAsSillDrops(int sill, int gain) =>
    Assert.Equal(new DoorLayout(1000, 2100, ConstructionType.Single).LeafHeight + gain, new DoorLayout(1000, 2100, ConstructionType.Single, sill).LeafHeight);
[Fact] public void Scene_LeafTopStays_BottomDrops()   // DoorSceneBuilder: верх створки тот же для 43 и 23, низ ниже на 20 мм; процедурный порог не тоньше 3 мм
```

- [ ] **Step 2: Run — FAIL.**
- [ ] **Step 3: Implement.** Сцена: `leafY1` не меняется, `leafY0 = leafY1 - LeafHeight·Mm`; высота процедурного порога = `max(Threshold - gain, 3)` мм. Все `new DoorLayout(...)` в `MainViewModel`/`DoorSceneBuilder` получают `Config.Construction.SillHeight`.
- [ ] **Step 4: Run — PASS, full suite — PASS.**

---

### Task 9: Проверка на рабочей модели вместе с пользователем

- [ ] **Step 1:** Запустить приложение, открыть тип «2 ПК 63 мм», шаг «Конструкция». Журнал: запись 1,25 мм, `Missing` пуст, сохранены только проектные документы.
- [ ] **Step 2:** ▲ на металле стойки → 1,35 мм в SolidWorks на всех 5 файлах стоек (проверить погашенную сторону сменой стороны петель на шаге «Размеры»).
- [ ] **Step 3:** Окно порога 23, металл 1,5, нержавейка → конфигурация «Поріг 23 мм», закривашка «поріг 23 мм», лист 1,5, вид нержавейки; габарит 23 × 63.
- [ ] **Step 4:** Цвет рамы 3590, полотна 9005 → внешние виды в SolidWorks и в сцене; повторный Live Sync без изменений не помечает документы изменёнными (нет запросов «сохранить?»).
- [ ] **Step 5:** Обновить `_session\README.md` (раздел «Тип 5»: что сделано, файлы, открытые вопросы).

---

## Результаты Task 2

Проверено 2026-10-27 на копиях в `C:\Temp\fdd-type5\` (рабочие файлы не менялись).

- **Толщина — не размер.** У стоек, порога и закривашки нет размера толщины (`D1..D12@…`, `Толщина@…`, `Thickness@…` не находятся). Рабочая запись: определение **базовой кромки** (`SMBaseFlange` → `GetDefinition` → `AccessSelections(doc, DispatchWrapper(null))` → `Thickness = мм/1000` → `ModifyDefinition(def, doc, DispatchWrapper(null))` → `ForceRebuild3(false)`). Запись через `SheetMetal` возвращает true, но ничего не меняет. Объект элемента после смены конфигурации отключается (`RPC_E_DISCONNECTED`) — получать заново.
- **Толщина одна на деталь, не по конфигурациям.** У порога (3 конфигурации, есть таблица параметров) и закривашки (2) запись в любой конфигурации меняет все. Значит, в SolidWorks уходит толщина **выбранного** порога; толщины остальных окон хранятся только в приложении.
- **Габарит порога и закривашки держится** (все кромки «материал внутри»): порог 23 при 1,7 мм — 836 × 23 × 63.
- **Габарит стойки растёт наружу:** глубина = 61,1 + 2·t (1,0 → 63,1; 1,25 → 63,6; 1,5 → 64,1), ширина 78 не меняется. Edge-Flange1 стоит «материал снаружи» (PositionType 2), но он влияет на ширину, не на глубину: при «внутри» ширина 77 − (t−1). `ReverseThickness` базовой кромки ничего не меняет. Размеры профиля замковой правой: `D1@Sketch1` = 8, `D2@Sketch1` = 41, кромки Edge-Flange1 D7 = 49, Edge-Flange2 D7 = 12, Edge-Flange3 D7 = 12, Ребро-кромка2 D7 = 8, Hem1 D7 = 16. У петльовой правой размер 41 называется `Back@Sketch1`. **Решение — за пользователем** (см. вопрос в журнале).
- **Порог переключается одним компонентом:** в `Рама 63 мм.SLDASM` компонент «Стійка нижня, поріг» → конфигурация «Поріг N мм». Конфигурации сборки сами выбирают деталь и закривашку: 43 → закривашка «поріг 33-43 мм», 33 и 23 → «поріг 23 мм».
- **Внешний вид работает:** `Extension.CreateRenderMaterial(p2m)` → `AddEntity(doc)` → `Extension.AddDisplayStateSpecificRenderMaterial(rm, 2, null, out, out)` (byref 3 и 4) → true. Шаблон: `GetExecutablePath` возвращает **папку** `C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS` (не exe), шаблон — `data\graphics\Materials\painted\powder coat\dark powdercoat.p2m`. Пробный `RAL 7016.p2m` назначен копии `Проба стійка.SLDPRT` — ждёт взгляда пользователя.
- Копии открываются без окна: `DocumentVisible(false, 1)` до `OpenDoc6`, вернуть `true` в `finally`.
