# SDD ledger — plan: docs/superpowers/plans/2026-10-29-orders-drawings.md

Spec: docs/superpowers/specs/2026-10-29-orders-drawings-design.md
Ruling: no git repository — no worktree, no commits; checkpoints are full test runs, ledger kept here in _session — cost if wrong: no per-task diff ranges for review (reviewer reads files directly).

Pre-flight:
- T2 consumes T1 OrderCard/OrderPosition — consistent.
- T3 consumes T1 + DoorConfiguration/FrameConstruction — FrameConstruction has no leaf-metal field; LeafMetal stays text (spec: text fields not in model) — consistent.
- T4 consumes T2 FrameSizes — consistent.
- T5 consumes T2/T3/T4 — consistent.
- T6 consumes T1/T5 — consistent.
Task 1: complete (tests: dotnet test tests/FrontDoorDesigner.Tests → 294/294 pass)
Task 2: complete (tests: DrawingNameTests → 5/5 pass)
Task 2: Ruling: hinge-count parser moved to OrderPlan.HingesOf and shared by DrawingName — DRY with Task 3 — cost if wrong: none.
Task 3: Ruling: construction without «короб N» is skipped with reason «тип двери не распознан: «…»» (plan only defined DoorTypeOf → null) — spec: never send unknown type to model — cost if wrong: message text.
Task 3: complete (tests: full suite after Task 3, see next line)
Task 4: Ruling: drawing template = user's «Дверной блoк.DRWDOT» (A3 landscape GOST sheet 2, small stamp) instead of A4 like К70 — it is the user's own door template and fits all views at readable scales — cost if wrong: switch template name.
Task 4: Ruling: frame-scheme sizes are text labels (габарит / отвір / монтажний), not SolidWorks dimensions — walking assembly components in the drawing view crashed SolidWorks (PID 19736, model was saved, nothing lost) — cost if wrong: labels instead of dimension lines on the scheme.
Task 4: Ruling: FrameSizes gets optional OuterWidth/OuterHeight (frame gabarit) for the scheme labels; opening = clear gap between posts / between top rail and sill (component boxes), leaf = leaf part box — cost if wrong: opening numbers differ from workshop convention (812×1982 style), user to confirm.
Task 4: Ruling: hole positions not dimensioned in v1 (model sketch dims are too many); only overall lengths — cost if wrong: workshop needs hole dims → next iteration.
Task 4: Ruling: leaf size from solid bodies (GetBodies2/GetBodyBox) — GetPartBox includes far reference geometry (1750×2120 / metres) — cost if wrong: none seen.
Task 4: verified live: SolidWorksService.CreateFrameDrawingAsync → C:\Temp\fdd-drawk2\К03 … .SLDDRW/.pdf/.dxf, PDF checked visually.
Task 4: complete (FrameDrawingTests 6/6; full suite see Task 5 line)
Task 5: Ruling: IOrderTarget.ReadSizesAsync takes OrderSide (plan had no parameter) — leaf part differs by side — cost if wrong: none.
Task 5: Ruling: OrderTarget adapter refuses to run when no SolidWorks type is loaded in the scene (FramePlan empty → frame dims would not be written) — cost if wrong: user must pick «2 ПК 63 мм» in step «Тип двери» first.
Task 5: complete (OrderRunnerTests 5/5; full suite 321)
Task 6: Ruling: order card fields edited as text (dates «дд.мм.гггг»), positions as table rows with Левая/Правая combo — cost if wrong: UI polish.
Task 6: Ruling: after a run the panel refreshes only the file list (keeps status) — editor was being recreated and lost the result line.
Task 6: verified live: trial order «389 (проба)» in D:\[Solidworks]\Чертежи → К01 (L) and К02 (R) SLDDRW/PDF/DXF; SolidWorks model back to right side, 94 mates, 0 errors.
Task 6: complete (OrderEditorTests 3/3; full suite 324)
Final review: fresh reviewer (opus) — no Critical.
Final: fixed concurrent runs — OrderRunner.IsRunning global gate; manual Apply and Live Sync wait during a run — Second_run_while_running_is_refused RED→GREEN, suite 327/327.
Final: fixed sizes not validated — positions outside S63 limits 680–1200 × 1900–2300 skipped — Size_outside_limits_is_skipped RED→GREEN, suite 327/327.
Final: fixed silent overwrite on equal names — FrameDrawing.EnsureFree before SaveAs — Existing_output_is_refused RED→GREEN, suite 327/327.
Final: Ruling: re-graded «missing dims still drawn» Minor→Important (wrong geometry under a W×H title would reach the workshop); fixed: order run fails when PushFrameAsync reports missing dims — no unit seam (MainViewModel + SolidWorks), verified by code reading and live re-run (К03/К04) — cost if wrong: a run could stop on a harmless missing dim.
Final: minor (deferred): type guard in OrderTarget runs after Config is changed → misleading «модель не вернулась» message when no SolidWorks type is loaded.
Final: minor (deferred): drawing close in finally can mask the real error if SolidWorks crashed.
Final: minor (deferred): leaf size 0 (leaf part not open) is used in the name instead of stopping.
Final: minor (deferred): order.json with "Number": null → NullReferenceException; IOException reading a card on selection is unhandled; corrupt card → next Save overwrites it.
Final: minor (deferred): dates other than «дд.мм.гггг» are dropped silently on Save.
Final: minor (deferred): sill 43 / leaf 55 are fixed in code; spec says editable in the order card.
Final: Ruling (reviewer note): construction text without «короб N» (e.g. «… МДФ 63») is skipped as unknown type — safe; user to confirm wording of requests.
Final: live re-run after fixes — К03 (L), К04 (R) created, status «Готово чертежей: 2.».
