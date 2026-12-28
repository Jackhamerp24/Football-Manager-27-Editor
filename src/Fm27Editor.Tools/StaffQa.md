# Staff QA

Run from the repository root with a disposable career already loaded. The watcher opens FM read-only. It never clicks, advances time, saves, or applies a change. Perform actions separately in FM or the editor. Keep generated traces outside version control.

    dotnet run --project src/Fm27Editor.Tools -c Release -- qa watch ../qa-ige 180 101,102,103 101=680/1/16,102=free 101=free
    dotnet run --project src/Fm27Editor.Tools -c Release -- qa replay ../qa-ige/trace.json
    dotnet run --project src/Fm27Editor.Tools -c Release -- qa compare ../qa-ige/trace.json ../qa-editor/trace.json
    dotnet run --project src/Fm27Editor.Tools -c Release -- qa history ../qa-ige/trace.json ../observations.json

Replace example staff IDs with actual UIDs. Use a new output directory each time. Start with the same save for each comparison. Wait for frame 0 before acting and for each subsequent frame before the next action. The timeout covers the whole scenario after initial discovery. A no-op, a fast change followed immediately by its reversal, or a change to unobserved fields can time out. Keep the game date unchanged. Start another run after loading a save.

- A step specifies one or more comma-separated changes. The example hires 101 into club 680, squad index 1, job 16, dismissing 102 in the same operation. The next step releases 101. Participant 103 must remain unchanged. Index 0 is the first team. Check squad order for the chosen career.
- To check the editor's Undo, use a step such as 101=680/0/2 followed by the separate argument undo. This checks all observed fields against the frame before that action.
- Two matching samples 350 ms apart trigger a checkpoint. The watcher loads the directory once, then reads only selected people, their contract and squad data and tracked manager/director posts. It records normalized fields including attributes, role ratings, dates and wage. No background agent runs in the app.
- A watch run expects contract terms to vary for the affected people. Use compare to require the exact recorded terms and initial values across two passing runs. Unexpected rating changes remain visible even if FM itself made them. Review those before adopting a reference. A passing comparison covers selected fields only. It cannot verify other staff, roster lists, career history, messages, or persistence.
- Each run produces trace.json and report.json. Replay and compare use saved files offline. A failed or interrupted run cannot serve as a passing reference. Exit codes are 0 for pass, 1 for a failed check, 2 for invalid input or setup, and 3 for inconclusive history.

## Independent history observations

Supply a separate JSON file per subject. Use chronological primary club spells, starting at a consistent point in the past and retaining every subsequent row. Normalize each role to the actual squad, including older rows that display a senior club for a youth role. Use independently observed dates. Never infer them from contract renewal dates.

    {
      "StaffId": 101,
      "Frames": [
        [],
        [{"Post":"680/1/16","Start":"2026-12-15","End":null}],
        [{"Post":"680/1/16","Start":"2026-12-15","End":"2026-12-15"}]
      ]
    }

An empty array means verified empty. Use null for a frame with missing evidence. The check compares history with observed jobs, separately from the intended steps. It requires the old spell to close on the action date, preserves earlier entries, accepts same-day rehires as distinct spells and checks Undo against the prior sequence. It assumes a single primary club job. Exclude simultaneous national jobs, playing records and honours. The watcher does not scrape the FM UI or search the heap for career data.
