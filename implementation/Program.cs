using System;

public static class Program {
    public static int Main(string[] args) {
        if (args.Length >= 7 && (args[0] == "XL81" || args[0] == "YL81")) {
            bool tagsReceiver = args[0] == "XL81";
            string tagsInput = args[1];
            string tagsLabelFile = args[2];
            string tagsOutput = args[3] == "-" ? null : args[3];
            int tagsPort = int.Parse(args[4]);
            int tagsThreads = int.Parse(args[6]);
            BandPsi.SessionLabelsTag81(tagsReceiver, tagsInput, tagsLabelFile, tagsOutput, tagsPort, tagsThreads);
            return 0;
        }
        if (args.Length >= 7 && (args[0] == "XL80" || args[0] == "YL80")) {
            bool tagsReceiver = args[0] == "XL80";
            string tagsInput = args[1];
            string tagsLabelFile = args[2];
            string tagsOutput = args[3] == "-" ? null : args[3];
            int tagsPort = int.Parse(args[4]);
            int tagsThreads = int.Parse(args[6]);
            BandPsi.SessionLabelsTag80(tagsReceiver, tagsInput, tagsLabelFile, tagsOutput, tagsPort, tagsThreads);
            return 0;
        }
        if (args.Length >= 7 && (args[0] == "XL82" || args[0] == "YL82")) {
            bool tagsReceiver = args[0] == "XL82";
            string tagsInput = args[1];
            string tagsLabelFile = args[2];
            string tagsOutput = args[3] == "-" ? null : args[3];
            int tagsPort = int.Parse(args[4]);
            int tagsThreads = int.Parse(args[6]);
            BandPsi.SessionLabelsTag82(tagsReceiver, tagsInput, tagsLabelFile, tagsOutput, tagsPort, tagsThreads);
            return 0;
        }
        if (args.Length >= 7 && (args[0] == "XL" || args[0] == "YL")) {
            bool labelsReceiver = args[0] == "XL";
            string labelsInput = args[1];
            string labelFile = args[2];
            string labelsOutput = args[3] == "-" ? null : args[3];
            int labelsPort = int.Parse(args[4]);
            int labelsPermille = int.Parse(args[5]);
            int labelsThreads = int.Parse(args[6]);
            string labelsSession = args.Length > 7 ? args[7] : null;
            BandPsi.SessionLabels(labelsReceiver, labelsInput, labelFile, labelsOutput, labelsPort, labelsPermille, labelsThreads, labelsSession);
            return 0;
        }
        if (args.Length >= 1 && args[0] == "SPLITAUDIT") {
            BandPsi.SplitAudit();
            return 0;
        }
        if (args.Length >= 1 && args[0] == "AESCHECK") {
            BandPsi.AesCheck();
            return 0;
        }
        if (args.Length >= 2 && args[0] == "DOMCHECK") {
            BandPsi.DomCheck(args[1]);
            return 0;
        }
        if (args.Length < 8) {
            Console.Error.WriteLine("usage: X|Y input output port permille threads verify tag82");
            Console.Error.WriteLine("   or: XL|YL input labelfile output port permille threads [sessionhex]");
            return 2;
        }
        bool receiver = args[0] == "X" || args[0] == "x";
        string input = args[1];
        string output = args[2] == "-" ? null : args[2];
        int port = int.Parse(args[3]);
        int permille = int.Parse(args[4]);
        int threads = int.Parse(args[5]);
        bool verify = bool.Parse(args[6]);
        bool tag82 = bool.Parse(args[7]);
        BandPsi.Session64(receiver, input, output, port, permille, threads, verify, tag82);
        return 0;
    }
}
