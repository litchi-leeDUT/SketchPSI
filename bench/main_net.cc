// Two-process FastPSI runner with shared x/y inputs.
// Usage:
//   fastpsi_net send 0 <port0> <port1> <y.txt>
//   fastpsi_net recv 1 <port0> <port1> <x.txt> [expected.txt] [intersection_out.txt]
// Rank 0 = sender (Y), rank 1 = receiver (X).
#include <algorithm>
#include <chrono>
#include <cstdint>
#include <fstream>
#include <iomanip>
#include <iostream>
#include <set>
#include <string>
#include <vector>

#include "examples/fastpsi/bokvsv2.h"
#include "examples/fastpsi/fastpsi.h"
#include "yacl/base/int128.h"
#include "yacl/crypto/hash/hash_utils.h"
#include "yacl/link/factory.h"

namespace {

std::vector<uint128_t> ReadItems(const std::string& path) {
  std::ifstream in(path);
  if (!in) {
    throw std::runtime_error("cannot open input: " + path);
  }
  std::vector<uint128_t> items;
  std::string line;
  while (std::getline(in, line)) {
    if (!line.empty() && line.back() == '\r') {
      line.pop_back();
    }
    if (!line.empty()) {
      items.push_back(yacl::crypto::Blake3_128(line));
    }
  }
  return items;
}

std::set<uint128_t> ReadExpected(const std::string& path) {
  std::set<uint128_t> out;
  std::ifstream in(path);
  if (!in) {
    throw std::runtime_error("cannot open expected: " + path);
  }
  std::string line;
  while (std::getline(in, line)) {
    if (!line.empty() && line.back() == '\r') {
      line.pop_back();
    }
    if (!line.empty()) {
      out.insert(yacl::crypto::Blake3_128(line));
    }
  }
  return out;
}

void WriteHashes(const std::string& path, std::vector<uint128_t>& values) {
  std::sort(values.begin(), values.end());
  values.erase(std::unique(values.begin(), values.end()), values.end());
  std::ofstream out(path);
  if (!out) {
    throw std::runtime_error("cannot open output: " + path);
  }
  for (auto v : values) {
    uint64_t hi = static_cast<uint64_t>(v >> 64);
    uint64_t lo = static_cast<uint64_t>(v);
    out << std::hex << std::setfill('0') << std::setw(16) << hi
        << std::setw(16) << lo << std::dec << "\n";
  }
}

double Ms(std::chrono::steady_clock::time_point a,
          std::chrono::steady_clock::time_point b) {
  return std::chrono::duration<double, std::milli>(b - a).count();
}

}  // namespace

int main(int argc, char** argv) {
  if (argc < 6) {
    std::cerr << "usage: " << argv[0]
              << " <send|recv> <0|1> <port0> <port1> <input> [expected] [out]\n";
    return 2;
  }
  const std::string role = argv[1];
  const int rank = std::stoi(argv[2]);
  const std::string port0 = argv[3];
  const std::string port1 = argv[4];
  const std::string input_path = argv[5];
  const std::string expected_path = argc > 6 ? argv[6] : "";
  const std::string out_path = argc > 7 ? argv[7] : "";
  if ((role == "send" && rank != 0) || (role == "recv" && rank != 1)) {
    std::cerr << "send requires rank 0, recv requires rank 1\n";
    return 2;
  }

  auto t_read0 = std::chrono::steady_clock::now();
  auto items = ReadItems(input_path);
  auto t_read1 = std::chrono::steady_clock::now();
  const int64_t n = static_cast<int64_t>(items.size());
  if (n <= 0) {
    std::cerr << "empty input\n";
    return 2;
  }

  yacl::link::ContextDesc desc;
  desc.id = "fastpsi";
  desc.parties.emplace_back("fastpsi-0", "127.0.0.1:" + port0);
  desc.parties.emplace_back("fastpsi-1", "127.0.0.1:" + port1);
  desc.connect_retry_times = 120;
  desc.connect_retry_interval_ms = 250;
  desc.recv_timeout_ms = 600000;
  desc.http_timeout_ms = 120000;
  desc.throttle_window_size = 0;

  auto t_conn0 = std::chrono::steady_clock::now();
  auto ctx = yacl::link::FactoryBrpc().CreateContext(desc, static_cast<size_t>(rank));
  ctx->ConnectToMesh();
  ctx->SetThrottleWindowSize(0);
  auto t_conn1 = std::chrono::steady_clock::now();

  // Same OKVS parameters as the upstream FastPSI main.
  OKVSBKV2 okvs(n, /*w=*/360, /*e=*/1.01);

  std::vector<uint128_t> intersection;
  auto t_proto0 = std::chrono::steady_clock::now();
  if (role == "send") {
    FastPsiSend(ctx, items, okvs);
  } else {
    intersection = FastPsiRecv(ctx, items, okvs);
  }
  auto t_proto1 = std::chrono::steady_clock::now();

  std::sort(intersection.begin(), intersection.end());
  intersection.erase(std::unique(intersection.begin(), intersection.end()),
                     intersection.end());

  bool expected_match = true;
  size_t expected_size = 0;
  if (role == "recv" && !expected_path.empty()) {
    auto expected = ReadExpected(expected_path);
    expected_size = expected.size();
    expected_match = (intersection.size() == expected.size());
    for (auto v : intersection) {
      if (expected.count(v) == 0) {
        expected_match = false;
        break;
      }
    }
  }
  if (role == "recv" && !out_path.empty()) {
    auto copy = intersection;
    WriteHashes(out_path, copy);
  }

  auto stats = ctx->GetStats();
  const uint64_t sent = stats->sent_bytes.load();
  const uint64_t recv = stats->recv_bytes.load();

  std::cout << "RESULT_JSON {"
            << "\"role\":\"" << role << "\","
            << "\"rank\":" << rank << ","
            << "\"n\":" << n << ","
            << "\"intersection\":" << intersection.size() << ","
            << "\"expected_size\":" << expected_size << ","
            << "\"expected_match\":" << (expected_match ? "true" : "false") << ","
            << "\"read_ms\":" << Ms(t_read0, t_read1) << ","
            << "\"connect_ms\":" << Ms(t_conn0, t_conn1) << ","
            << "\"protocol_ms\":" << Ms(t_proto0, t_proto1) << ","
            << "\"send_bytes\":" << sent << ","
            << "\"recv_bytes\":" << recv << ","
            << "\"total_bytes\":" << (sent + recv)
            << "}" << std::endl;
  return expected_match ? 0 : 3;
}
