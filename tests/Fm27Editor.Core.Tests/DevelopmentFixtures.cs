using Fm27Editor.Core.Players;
using Fm27Editor.Core.Staff;

namespace Fm27Editor.Core.Tests;

internal static class DevelopmentFixtures
{
    public static PlayerRecord Player(int id,short ca=100,ulong address=10000,string name="Ada") => new()
    {
        Id=id,Address=address,VtableRva=10,FirstName=name,LastName="Example",DateOfBirth=new(2005,2,12),
        CurrentAbility=ca,PotentialAbility=180,HomeReputation=0,CurrentReputation=0,WorldReputation=0,Height=182,
        AttributeScale=5,RawAttributes=Enumerable.Repeat((byte)60,Enum.GetValues<PlayerAttribute>().Length).ToArray(),
        Positions=[0,0,0,0,0,0,0,0,0,0,0,20,0,0],Personality=new byte[8]
    };
    public static StaffRecord Manager(int id=1) => new()
    {
        Id=id,FullName="Manager "+id,Address=100,StaffAddress=102,Attributes=[],Personality=[],Kind=new(0,0,0,null,true)
    };
}
