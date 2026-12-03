# Toolchain

Platform: WSL, Ubuntu 24.04.4 LTS (distribution `Ubuntu`), opam 2.3.0 switch `ranvier-proofs`.
`./build.sh proofs build` and `./build.sh proofs check` re-execute themselves in that distribution when started from Git Bash;
set `RANVIER_WSL_DISTRO` to use another distribution name.

| Component | Version |
|---|---|
| OCaml | 4.14.2 (`ocaml-base-compiler`) |
| Rocq (`rocq-core`, `rocq-runtime`) | 9.1.0 |
| `rocq-stdlib` | 9.2.0 |
| stdpp (`rocq-stdpp`) | 1.13.0 |
| Iris (`rocq-iris`, `rocq-iris-heap-lang`) | 4.5.0 |
| zarith | 1.14 |

## Why WSL and not the Windows installer

Rocq Platform 2026.07.0 for Windows (Rocq 9.1.0, signed by INRIA) installs per user without
elevation, and the HeapLang smoke theorem compiles with it. It ships no `make`, which
`rocq makefile` requires, so `./build.sh proofs build` cannot run there. WSL is the fallback the plan names.

## Reproducing the switch

The WSL account has no `sudo`. Three prerequisites were therefore installed in user space:
the `opam` binary, GMP 6.3.0 (headers for zarith, prefix `~/.local/gmp`), and a Python `unzip`
shim in `~/.local/bin` (opam requires an `unzip` command). `./build.sh proofs build` exports the GMP paths
when `~/.local/gmp` exists.

```sh
export PATH=$HOME/.local/bin:$PATH
export CPATH=$HOME/.local/gmp/include LIBRARY_PATH=$HOME/.local/gmp/lib LD_LIBRARY_PATH=$HOME/.local/gmp/lib
export OPAMASSUMEDEPEXTS=1 OPAMYES=1
opam init --bare --disable-sandboxing --no-setup
opam switch create ranvier-proofs ocaml-base-compiler.4.14.2
eval "$(opam env --switch=ranvier-proofs)"
opam repo add rocq-released https://rocq-prover.org/opam/released
opam repo add iris-dev https://gitlab.mpi-sws.org/iris/opam.git
opam update
opam install -j16 rocq-core.9.1.0 rocq-stdlib rocq-iris-heap-lang.4.5.0
```

On a machine with `sudo`, install `libgmp-dev`, `unzip` and `bubblewrap` with apt and drop the
user-space workarounds and `--disable-sandboxing`.

## Differential check

`differential/run.sh 2000` takes about 15 seconds on the development machine, plus a process restart of about 5 seconds per
fatal program. `./build.sh proofs differential` needs OCaml and the .NET SDK, and no Rocq, stdpp or Iris: it compiles the committed
`differential/engine.ml` with `ocamlopt` alone, with no opam package beyond the compiler. Locally it takes OCaml from the
switch above and the Windows `dotnet.exe` through interop. The workflow `proofs-differential.yml` installs OCaml 4.14.2 with
`ocaml/setup-ocaml@v3` and the SDK from `global.json` with `actions/setup-dotnet@v6`, on `ubuntu-latest`.

## Documentation

`./build.sh proofs docs` renders the theories with [rocqnavi](https://github.com/affeldt-aist/rocqnavi), pinned at commit `95e370f`
(2026-11-04). Rocqnavi is GPL-2.0, so its source stays out of this repository: when the binary is missing, `./build.sh proofs docs` clones it
at the pin into the ignored folder `docs/.rocqnavi/` and builds it. It has its own opam switch, and the project's switch stays
untouched. The pages load Markdown, syntax highlighting and fonts from CDNs when viewed.

```sh
opam switch create rocqnavi ocaml-base-compiler.4.14.2 --no-switch
opam install --switch=rocqnavi dune ocamlfind dune-glob yojson
```

`-external https://plv.mpi-sws.org/coqdoc/stdpp stdpp` links stdpp's names to its published documentation. Rocqnavi has no
script option, so `./build.sh proofs docs` inserts the tag for `docs/ranvier.js` before `</body>`.

## Navigator site

`./build.sh proofs site` builds a second rendering of the theories with `Nacara.Plugin.Rocq` and `FSharp.Data.Rocq` from
[FSharp.Data.Rocq](https://github.com/ranvier-org/FSharp.Data.Rocq), at the version in `site/Ranvier.Proofs.Site.fsproj`. It needs
this toolchain, `python3` and the .NET SDK, and no second opam switch.

The workflow `proofs-site.yml` runs `./build.sh proofs check` and `./build.sh proofs site` on `ubuntu-latest`, and uploads the pages as the artifact
`proofs-site`. The workflow `docs.yml` places the newest artifact from `master` at `/proofs/` of the Pages deployment. Its opam
cache key is the hash of this file, so a version change here rebuilds the toolchain. A version change also needs the matching
change to the install command in `proofs-site.yml`.

## Commands

- Build: `./build.sh proofs build`
- Audit: `./build.sh proofs check`
- Differential check: `./build.sh proofs differential [--count N] [--seed S]`
- Documentation: `./build.sh proofs docs`
- Navigator site: `./build.sh proofs site`
- Run a command in the toolchain environment: `./build.sh proofs exec CMD -- ARGS`

## Smoke theorem

Compiles under both the Windows install and the WSL switch:

```rocq
From iris.heap_lang Require Import proofmode notation.
Lemma smoke `{!heapGS Σ} (l : loc) : l ↦ #1 ⊢ WP !#l {{ v, ⌜v = #1⌝ ∗ l ↦ #1 }}.
Proof. iIntros "H". wp_load. iFrame. done. Qed.
```
