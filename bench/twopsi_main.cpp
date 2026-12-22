// Round-34 two-party network harness for volepsi (RR22-Baxos / RR22-Ribbon).
// This is a thin entry point around volePSI::doFilePSI (the library's own
// file-based two-process mode).  The only protocol-adjacent change is in the
// patched fileBased.cpp: an -nt threads option and JSON timing/byte output.
#include "volePSI/fileBased.h"
#include "cryptoTools/Common/CLP.h"

int main(int argc, char** argv)
{
    oc::CLP cmd;
    cmd.parse(argc, argv);
    if (cmd.isSet("in"))
    {
        volePSI::doFilePSI(cmd);
        return 0;
    }
    std::cout << "usage: twopsi -in FILE (-csv|-bin) -r 0|1 [-server 0|1] "
                 "-ip HOST:PORT -nt THREADS -okvs baxos|ribbon "
                 "[-seed S] [-out FILE] [-malicious] [-v]" << std::endl;
    return 0;
}
