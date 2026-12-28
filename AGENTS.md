# Working on SqlPlanAnalyser

- Use C# and .NET 10 with nullable references. Keep dependencies free, open source and necessary. Prefer descriptive names, focused classes and simple composition.
- Keep Core, ShowPlan, Analysis and Visualisation independent of Windows and WPF. Core owns shared data. ShowPlan maps XML to reported data. Analysis owns calculations and diagnostic rules. Visualisation owns layout and presentation models.
- Keep unknown operators and original XML accessible. Scope metadata to its reporting operator. Preserve missing values, zeroes, individual worker counters and statement boundaries. Never use NodeId alone as a global key.
- Keep computed metrics separate from reported data. Label reliability as directly reported, derived, estimated or unavailable. Document and test each timing assumption. Never blindly subtract child times or present summed worker durations as wall time.
- Use CommunityToolkit.Mvvm for state and commands. Limit code-behind to view integration. Use AvalonEdit for highlighted text and DrawingVisual for future graph rendering. Keep expensive work off the dispatcher, support cancellation and surface failures.
- Add representative sanitized fixtures and xUnit tests for parsing or analysis changes. Avoid fixed limits on operator, statement or thread counts. Keep sensitive plan data out of source control.
- Run `dotnet build SqlPlanAnalyser.slnx -c Release` and `dotnet test SqlPlanAnalyser.slnx -c Release --no-build`. Check desktop changes on Windows using the README walkthrough. Report what was actually verified.

- Put each class, record and interface in its own matching file. Keep WPF partial classes in the corresponding .xaml.cs file.
- Define external resource contracts in Core. Keep file dialogs, file I/O, network and database access in Infrastructure. Wire implementations at application startup and consume only interfaces elsewhere. Keep ShowPlan stream-based.
- Follow TIMING.md before adding calculations. Repeat VALIDATION.md for changes to capture handling.
