---
paths:
  - "Build/**"
  - "build.sh"
  - "build.cmd"
---

# Build pipeline

Run repository commands with `./build.sh` or `.\build.cmd` on Windows. The wrapper publishes
`Build/Build.fsproj` as a NativeAOT executable when its inputs change.

Add typed commands and stages to the Build project. Mount them in `runCli` so the schema,
plan and interactive runner expose their arguments. Define shared arguments once and reuse the
same stage when multiple commands perform the same operation. Give optional settings defaults
appropriate to this repository. Use explicit subcommands for changes to the working tree.

Use `when'` to make a stage conditional at execution time. Build paths from the checkout root
so the driver can compile before dependent artifacts exist. Preserve child argument boundaries,
exit codes and the working directory required by each tool.
