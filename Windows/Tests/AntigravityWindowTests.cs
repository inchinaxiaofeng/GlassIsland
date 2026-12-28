using System;
using ClawdIsland;

// Pure URL origin, sidebar matching and virtualized scroll tests without touching live windows.
static class AntigravityWindowTests
{
    const string IdA="2687b1ed-be41-436c-af54-f7f1579397dd";
    const string IdB="4956bef2-e659-4609-8d06-e608e1adb28d";
    const string IdC="1b47dde6-790a-4b79-90ed-5eee4b6c2aac";

    static void Check(bool ok,string reason)
    {
        if (!ok) throw new Exception(reason);
    }

    static void Main()
    {
        Uri hub=AntigravityWindow.ParseHub("http://127.0.0.1:57857/c/"+IdA+"?project=c21247d5-c9e2-4585-b6da-50486141ae47");
        Check(hub!=null && hub.Port==57857,"accept loopback hub document");
        foreach (string bad in new[]{
            null,"","data:text/html,<html></html>","https://127.0.0.1:57857/c/"+IdA,
            "http://localhost:57857/c/"+IdA,"http://127.0.0.1/c/"+IdA,
            "http://user@127.0.0.1:57857/c/"+IdA,"http://example.com:57857/c/"+IdA})
            Check(AntigravityWindow.ParseHub(bad)==null,"reject non-loopback or shell hub: "+bad);

        Check(AntigravityWindow.ConversationId("http://127.0.0.1:57857/c/"+IdA+"?project=abc",hub)==IdA,
              "extract conversation UUID with query");
        Check(AntigravityWindow.ConversationId("http://127.0.0.1:57857/c/"+IdB.ToUpperInvariant(),hub)==IdB,
              "normalize uppercase UUID");
        foreach (string badLink in new[]{
            null,"","http://127.0.0.1:57858/c/"+IdA,"https://127.0.0.1:57857/c/"+IdA,
            "http://127.0.0.1:57857/","http://127.0.0.1:57857/customizations",
            "http://127.0.0.1:57857/c/"+IdA+"/extra","http://127.0.0.1:57857/c/not-a-guid",
            "http://127.0.0.1:57857/c/00000000-0000-0000-0000-000000000000",
            "http://example.com:57857/c/"+IdA})
            Check(AntigravityWindow.ConversationId(badLink,hub)==null,"reject non-matching conversation link: "+badLink);

        Check(AntigravityWindow.IsSidebarContainer("边栏","","导航"),"Chinese sidebar name");
        Check(AntigravityWindow.IsSidebarContainer("Sidebar","","navigation"),"English sidebar name");
        Check(AntigravityWindow.IsSidebarContainer("","h-full w-full flex flex-col pb-2 bg-sidebar","组"),"bg-sidebar class");
        Check(!AntigravityWindow.IsSidebarContainer("主内容","chat-body","组"),"reject chat prose container");

        var search=new AntigravityWindow.SidebarSearch();
        bool down;
        Check(search.Next(IdA,IdA,out down)==null,"single-item list does not scroll");
        Check(search.Next(IdA,IdB,out down)==IdB && down,"first scroll goes down");
        Check(search.Next(IdA,IdC,out down)==IdC && down,"second scroll goes down on new edge");
        Check(search.Next(IdA,IdC,out down)==IdA && !down,"repeated bottom flips upward");
        Check(search.Next(IdA,IdC,out down)==null,"repeated top terminates bounded search");

        var bounded=new AntigravityWindow.SidebarSearch();
        for (int i=1;i<=3;i++)
            Check(bounded.Next("first-0","last-"+i,out down)=="last-"+i && down,"max 3 down steps");
        for (int i=1;i<=5;i++)
            Check(bounded.Next("first-"+i,"last-4",out down)=="first-"+i && !down,"max 5 up steps");
        Check(bounded.Next("first-6","last-5",out down)==null,"bounded after 3 down and 5 up");

        Console.WriteLine("Passed Antigravity window URL, sidebar and bounded scroll checks.");
    }
}
