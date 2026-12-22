# External comparison harnesses

The adapters require upstream builds. Reviewers can check recorded tables without installing them.

| Runner | Snapshot | Integration |
| --- | --- | --- |
| kkrt_twopsi.cpp | libPSI 1159df1 | Link matching libOTe and cryptoTools. Use one channel and statistical parameter 40. |
| twopsi_main.cpp | volePSI 1ecfe79 | Use git apply on rr22.patch in the upstream checkout. Build with fileBased.cpp and select -okvs baxos or -okvs ribbon. See volePSI-LICENSE. |
| main_net.cc | FastPSI 406f8ee, YACL 620018e | Build against examples/fastpsi and YACL brpc. The original build used AVX-512. See the source header for role and file arguments. |

Table 3 used separate processes on a Xeon Gold 6530 running Ubuntu 22.04. Each party held 1,048,576 items with 128 common items. Each configuration ran five times. Receiver timing includes protocol setup but excludes input reading and connection establishment.

For the controlled links use Node.js with relay.mjs LISTEN_PORT TARGET_PORT MBPS RTT_MS for one connection or relay_multi.mjs for a shared rate across connections. Use 10 or 100 Mbps and 40 ms RTT. FastPSI used a relay in each direction for brpc. Other protocols used one bidirectional relay. Use only synthetic data on loopback.

input_hashes.csv records the original Wi-Fi input digests. Historical measurement identifiers are preserved for pairing. Repeating all timings requires external dependencies and a separate measurement campaign.
