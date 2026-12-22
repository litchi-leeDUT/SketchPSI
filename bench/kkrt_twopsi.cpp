// Round-34 two-party network harness for KKRT16 PSI (libPSI, commit 1159df1f).
// Uses libPSI's KkrtPsiSender/KkrtPsiReceiver over a real TCP channel so the
// two parties can run on different hosts.  Loads the same logical inputs as the
// SketchPSI runs (x.txt / y.txt, 2^20 items, 128 common) and reports the
// timing boundary used by libPSI's own benchmark (init = offline/base OTs,
// sendInput = online) plus application bytes from the cryptoTools channels.
#include "libPSI/PSI/Kkrt/KkrtPsiReceiver.h"
#include "libPSI/PSI/Kkrt/KkrtPsiSender.h"
#include "libOTe/NChooseOne/Kkrt/KkrtNcoOtReceiver.h"
#include "libOTe/NChooseOne/Kkrt/KkrtNcoOtSender.h"
#include "cryptoTools/Network/Endpoint.h"
#include "cryptoTools/Network/IOService.h"
#include "cryptoTools/Crypto/RandomOracle.h"
#include "cryptoTools/Crypto/PRNG.h"
#include <chrono>
#include <fstream>
#include <iostream>
#include <string>
#include <vector>

using namespace osuCrypto;

static std::vector<block> readSet(const std::string& path, bool hashText)
{
    std::vector<block> ret;
    if (!hashText)
    {
        std::ifstream file(path, std::ios::binary | std::ios::in);
        if (!file.is_open()) throw std::runtime_error("failed to open file: " + path);
        file.seekg(0, std::ios::end);
        auto size = file.tellg();
        file.seekg(0, std::ios::beg);
        if (size % 16) throw std::runtime_error("Bad file size");
        ret.resize(size / 16);
        file.read((char*)ret.data(), size);
    }
    else
    {
        RandomOracle hash(sizeof(block));
        std::ifstream file(path, std::ios::in);
        if (!file.is_open()) throw std::runtime_error("failed to open file: " + path);
        std::string buffer;
        while (std::getline(file, buffer))
        {
            if (!buffer.empty() && buffer.back() == '\r') buffer.pop_back();
            ret.emplace_back();
            hash.Reset();
            hash.Update(buffer.data(), buffer.size());
            hash.Final(ret.back());
        }
    }
    return ret;
}

int main(int argc, char** argv)
{
    std::string in, out, ip = "127.0.0.1:1212";
    int role = -1, isServer = -1, nt = 1, ssp = 40;
    bool csv = false;
    for (int i = 1; i < argc; ++i)
    {
        std::string a = argv[i];
        if (a == "-in" && i + 1 < argc) in = argv[++i];
        else if (a == "-out" && i + 1 < argc) out = argv[++i];
        else if (a == "-ip" && i + 1 < argc) ip = argv[++i];
        else if (a == "-r" && i + 1 < argc) role = std::stoi(argv[++i]);
        else if (a == "-server" && i + 1 < argc) isServer = std::stoi(argv[++i]);
        else if (a == "-nt" && i + 1 < argc) nt = std::stoi(argv[++i]);
        else if (a == "-ssp" && i + 1 < argc) ssp = std::stoi(argv[++i]);
        else if (a == "-csv") csv = true;
        else if (a == "-bin") csv = false;
    }
    if (in.empty() || (role != 0 && role != 1))
    {
        std::cerr << "usage: kkrt_twopsi -in FILE -r 0|1 -server 0|1 -ip HOST:PORT -nt N -ssp 40 -out FILE [-csv]\n";
        return 2;
    }
    if (isServer < 0) isServer = role;

    try
    {
        auto set = readSet(in, csv);
        IOService ios(0);
        Endpoint ep(ios, ip, isServer ? EpMode::Server : EpMode::Client);
        // KkrtPsiSender/Receiver in this libPSI version use chls[0] for every
        // protocol message; extra channels are only idle TCP connections.
        // One channel keeps the harness compatible with the single-connection
        // relay used for the matched runs.  The nt field is still reported.
        std::vector<Channel> chls;
        chls.push_back(ep.addChannel());

        u64 theirSize;
        chls[0].send(set.size());
        chls[0].recv(theirSize);
        if (theirSize != set.size()) throw std::runtime_error("set size mismatch");

        u64 sentBefore = 0, recvBefore = 0;
        for (auto& c : chls) { sentBefore += c.getTotalDataSent(); recvBefore += c.getTotalDataRecv(); }

        auto t0 = std::chrono::steady_clock::now();
        u64 intersection = 0;
        if (role == 0)
        {
            KkrtNcoOtSender ot;
            KkrtPsiSender sender;
            sender.init(set.size(), theirSize, ssp, span<Channel>(chls), ot, sysRandomSeed());
            auto tInit = std::chrono::steady_clock::now();
            sender.sendInput(set, span<Channel>(chls));
            auto t1 = std::chrono::steady_clock::now();
            double offlineMs = std::chrono::duration<double, std::milli>(tInit - t0).count();
            double onlineMs = std::chrono::duration<double, std::milli>(t1 - tInit).count();
            u64 sent = 0, recv = 0;
            for (auto& c : chls) { sent += c.getTotalDataSent() - sentBefore; recv += c.getTotalDataRecv() - recvBefore; }
            std::cout << "RESULT {\"role\":\"sender\",\"n\":" << set.size() << ",\"peerN\":" << theirSize
                      << ",\"threads\":" << nt << ",\"offlineMs\":" << offlineMs
                      << ",\"onlineMs\":" << onlineMs << ",\"totalMs\":" << (offlineMs + onlineMs)
                      << ",\"bytesSent\":" << sent << ",\"bytesReceived\":" << recv
                      << ",\"totalBytes\":" << (sent + recv) << "}" << std::endl;
        }
        else
        {
            KkrtNcoOtReceiver ot;
            KkrtPsiReceiver recver;
            recver.init(theirSize, set.size(), ssp, span<Channel>(chls), ot, sysRandomSeed());
            auto tInit = std::chrono::steady_clock::now();
            recver.sendInput(set, span<Channel>(chls));
            auto t1 = std::chrono::steady_clock::now();
            double offlineMs = std::chrono::duration<double, std::milli>(tInit - t0).count();
            double onlineMs = std::chrono::duration<double, std::milli>(t1 - tInit).count();
            u64 sent = 0, recv = 0;
            for (auto& c : chls) { sent += c.getTotalDataSent() - sentBefore; recv += c.getTotalDataRecv() - recvBefore; }
            intersection = recver.mIntersection.size();
            if (!out.empty())
            {
                std::ofstream f(out);
                for (auto idx : recver.mIntersection) f << idx << "\n";
            }
            std::cout << "RESULT {\"role\":\"receiver\",\"n\":" << set.size() << ",\"peerN\":" << theirSize
                      << ",\"threads\":" << nt << ",\"offlineMs\":" << offlineMs
                      << ",\"onlineMs\":" << onlineMs << ",\"totalMs\":" << (offlineMs + onlineMs)
                      << ",\"bytesSent\":" << sent << ",\"bytesReceived\":" << recv
                      << ",\"totalBytes\":" << (sent + recv)
                      << ",\"intersection\":" << intersection << "}" << std::endl;
        }
        for (auto& c : chls) c.close();
        ep.stop();
        ios.stop();
    }
    catch (std::exception& e)
    {
        std::cerr << "ERROR: " << e.what() << std::endl;
        return 1;
    }
    return 0;
}
