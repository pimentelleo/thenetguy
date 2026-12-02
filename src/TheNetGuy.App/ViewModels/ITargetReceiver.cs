namespace TheNetGuy.App.ViewModels;

public interface ITargetReceiver
{
    void ReceiveTarget(string target, string? secondary = null, bool autoStart = false);
}
