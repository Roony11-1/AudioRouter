namespace AudioRouter.Core.Domain.Models;

public abstract class AudioSessionState
{
    public abstract bool IsAvaliable { get; }

    private AudioSessionState()
    {
        
    }

    public sealed class Active : AudioSessionState
    {
        public override bool IsAvaliable => true;
        public override string ToString() => "Active";
    }

    public sealed class Inactive : AudioSessionState
    {
        public override bool IsAvaliable => false;
        public override string ToString() => "Inactive";
    }

    public sealed class Expired : AudioSessionState
    {
        public override bool IsAvaliable => false;
        public override string ToString() => "Expired";
    }
}