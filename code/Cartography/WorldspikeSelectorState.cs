namespace Gearwright.Cartography;

internal sealed record WorldspikeSelectorState(string Phase, float Charge, string Selected,
    string[] Options, string Status,bool Predicting=false);
