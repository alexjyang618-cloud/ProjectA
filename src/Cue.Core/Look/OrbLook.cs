namespace Cue.Core.Look;

/// <summary>What the dots of the orb do. docs/DESIGN.md says when.</summary>
public enum OrbLook { Rest, Listening, Thinking, Reading, Searching, Clicking, Typing, Working, Command, Scene, Slow, Waiting, Open }

/// <summary>One dot as it is now. X and Y are in radii of the ball, Y up; R is in units of a 60 unit orb; A is 0 to 1.</summary>
public readonly record struct OrbDot(double X, double Y, double R, double A);
