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
    }

    public sealed class Unplugged : AudioDeviceState
    {
        public override bool CanBeSelected() => false;
    }

    public sealed class NotPresent : AudioDeviceState
    {
        public override bool CanBeSelected() => false;
    }
}