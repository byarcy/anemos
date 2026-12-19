namespace Anemos.NoDirect3D
{
    /// <summary>
    /// Empty on purpose. WPF loads d3d9.dll even when it draws with the processor, and that loads the driver of the GPU
    /// that has the screen. NVIDIA's driver then counts Anemos as a program that uses its GPU and does not give the screen
    /// back to the Intel one after a game. Windows looks in the program's own folder first, finds this library instead,
    /// and WPF draws without any graphics driver.
    /// </summary>
    internal static class Nothing { }
}
