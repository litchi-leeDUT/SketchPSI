# SketchPSI: Reducing Return Traffic in Private Set Intersection

[Paper](paper/SketchPSI.pdf) | [LaTeX source](paper/SketchPSI.tex) | [Protocol overview](paper/Figure1.pdf) | [Implementation](implementation/) | [Measurements](results/)

Zhiyi Li, Tianpei Lu, Zhan Qin, Bingsheng Zhang, Yuejin Du and Kui Ren  
Zhejiang University

SketchPSI reduces the communication required to compare pseudorandom labels in private set intersection. This snapshot contains the two-party implementation, measurements, the manuscript and offline checks. Use synthetic inputs only. The prototype assumes trusted transport and does not implement a secure deployment environment.

## 1. Check the reported results

From a fresh checkout, run the following with Python 3.10 or later. No downloads, network, TeX or external Python packages are needed.

    python3 -B verify.py

This checks SHA-256 file integrity, recomputes the experimental summaries, matches the three tables against paper/SketchPSI.tex and evaluates the arithmetic in the error bounds. A successful run ends with “All arithmetic checks passed.” The checks use the stated event counts and assumptions. They cannot establish the simulation proof or the hardness of any assumption.

| Paper location | Evidence under results/ | Interpretation |
| --- | --- | --- |
| Tables 1 and 2 | wifi_trials.csv, wifi_summary.csv, paired_differences.csv | 190 trials in 38 groups including 80 unshaped and 110 rate-limited trials. Table 1 uses 10 Mbps. Table 2 uses four rates and paired time differences. Shared runs count once. |
| Table 3 | evidence/fastpsi/FASTPSI_FINAL_TABLE.csv and FASTPSI_FINAL_TABLE_MEDIANS.csv | 90 trials, six configurations, three link settings, five repetitions each. The paper reports the two rate-limited settings. |
| Decoder and memory | evidence/independent_bench.json, split_audit.txt, memory/ | Six decoder runs, eleven injected patterns and 50 per-party records. Historical Session.cs and IndependentSplitDecoder.cs are evidence, outside the main build. |
| Appendix and historical measurements | measurements.csv, summary.csv, historical_tables.tex | 235 earlier records. The historical TeX file is a validation fixture, separate from the manuscript. |

Time columns in raw data use milliseconds unless indicated. Tables report medians in seconds and decimal MB. Count application bytes in both directions once per session. Table 2 subtracts SketchPSI time from Tag82 time within a pair. Never pool the Wi-Fi and same-host batches.

## 2. Run the protocol locally

Use a little-endian x86-64 Linux machine, Python 3.10+ and the .NET 11 SDK. The C# project uses the SDK libraries. From the repository root run

    dotnet build implementation -c Release -p:NuGetAudit=false
    python3 run.py
    python3 run.py --log-n 20 --permille 50
    python3 run.py --log-n 20 --permille 85
    python3 run.py --log-n 20 --permille 50 --tag82

The first trial uses 65,536 items per party. Each invocation starts two local processes, checks the entire intersection against 128 expected items and discards temporary files. The launcher clears PSI environment overrides to keep both endpoints on loopback. Each process prints its own measurements. The timing includes setup. Local loopback timings should differ from the rate-limited experiments.

| Input size per party | Configuration | Expected totalBytes |
| --- | --- | ---: |
| 1,048,576 | SketchPSI, 50 per mille, OKVS rate 0.952 | 15,351,459 |
| 1,048,576 | SketchPSI, 85 per mille, OKVS rate 0.921 | 15,646,371 |
| 1,048,576 | Tag82, 50 per mille | 17,643,714 |

The original data identifiers qa50 and SketchPSI-5% refer to the first configuration. qa85 and SketchPSI-8.5% refer to the second. The rate is n/m after table alignment. Tag82 shares the label generator and uses a sorted fingerprint return. It requires log-n 20.

To inspect deterministic inputs, run the following with a new destination directory. Supported exponents are 16, 18 and 20.

    python3 run.py --log-n 20 --generate inputs

The receiver holds item/0 through item/(n-1). The sender enumerates item/(2n-129) down to item/(n-128). The files use UTF-8 and LF. See bench/input_hashes.csv for the original input digests.

## 3. External comparisons and scope

See [the benchmark notes](bench/README.md). The offline checks reproduce table entries from recorded measurements. The local runner covers SketchPSI and Tag82. Full external baseline builds, SDK binaries, orchestration credentials and remote execution scripts are not distributed.

The project targets research evaluation. The source preserves the measured implementation, including two CA2014 analyzer warnings in SoftAes.cs. No production security claim is implied. Third-party code retains its original terms. See the repository [MPL 2.0 license](LICENSE) and the [volePSI notice](bench/volePSI-LICENSE).

## 4. Build the paper

Use TeX Live with the Springer LNCS class, TikZ, microtype and hyperref. Run the following from the repository root.

    cd paper
    mkdir -p build
    latexmk -pdf -outdir=build SketchPSI.tex

References are included in the source. The manuscript and the standalone figure both use overview.tex. Build outputs stay separate from the supplied PDFs.
