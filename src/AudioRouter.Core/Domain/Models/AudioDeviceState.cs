namespace AudioRouter.Core.Domain.Models;

public abstract class AudioDeviceState
{
    public abstract bool CanBeSelected();

    private AudioDeviceState()
    {
        
    }

    public sealed class Active : AudioDeviceState
    {
        public override bool CanBeSelected() => true;
        public override string ToString() => "Active";
    }

    public sealed class Unplugged : AudioDeviceState
    {
        public override bool CanBeSelected() => false;
        public override string ToString() => "Unplugged";
    }

    public sealed class NotPresent : AudioDeviceState
    {
        public override bool CanBeSelected() => false;
        public override string ToString() => "Not Present";
    }
}