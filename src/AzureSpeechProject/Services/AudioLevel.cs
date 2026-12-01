namespace AzureSpeechProject.Services;

internal readonly record struct AudioLevel(double PeakDbfs, double RmsDbfs);
