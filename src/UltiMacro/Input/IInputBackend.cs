using UltiMacro.Models;

namespace UltiMacro.Input;

/// <summary>A way of delivering mouse and keyboard input: software injection or a hardware HID board.</summary>
public interface IInputBackend
{
    string Name { get; }
    void MoveTo(int x, int y);
    void MouseDown(MouseBtn button);
    void MouseUp(MouseBtn button);
    void Scroll(int clicks);
    void KeyDown(int vk);
    void KeyUp(int vk);
    void TypeText(string text);
    /// <summary>Releases anything still held, so a stopped macro never leaves keys stuck.</summary>
    void ReleaseAll();
}
