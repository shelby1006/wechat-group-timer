using System;
using System.IO;
using System.Threading;

namespace GroupTimer {
  public static class Claim {
    public static int Main(string[] args) {
        Files store = new Files(args[0]);
        DateTime slot=new DateTime(2026,12,17,12,1,2);
        while(!File.Exists(args[1]))Thread.Sleep(10);
        Console.WriteLine(store.Reserve("repeatable-id",slot) ? "RESERVED" : "DUPLICATE");
        return 0;
    }
  }
}
