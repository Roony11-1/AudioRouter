namespace AudioRouter.Core.Domain.Models;

public abstract class AudioDeviceState
{
    public abstract bool IsAvaliable { get; }

    private AudioDeviceState()
    {
        
    }

    public sealed class Active : AudioDeviceState
    {
        public override bool IsAvaliable => true;
        public override string ToString() => "Active";
    }

    public sealed class Disabled : AudioDeviceState
    {
        public override bool IsAvaliable => false;
        public override string ToString() => "Disabled";
    }

    public sealed class Unplugged : AudioDeviceState
    {
        public override bool IsAvaliable => false;
        public override string ToString() => "Unplugged";
    }

    public sealed class NotPresent : AudioDeviceState
    {
        public override bool IsAvaliable => false;
        public override string ToString() => "Not Present";
    }
}