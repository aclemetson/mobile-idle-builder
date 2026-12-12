using System;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Sets <see cref="GameLogger.MinLevel"/> until disposed. Editor test runs mute warnings
    /// (EditModeTestsSaveDirectory), so a test that expects one with LogAssert opens a Warning scope first.
    /// </summary>
    public readonly struct LogLevelScope : IDisposable
    {
        readonly LogLevel _previous;

        public LogLevelScope(LogLevel level)
        {
            _previous = GameLogger.MinLevel;
            GameLogger.MinLevel = level;
        }

        public void Dispose() => GameLogger.MinLevel = _previous;
    }
}
