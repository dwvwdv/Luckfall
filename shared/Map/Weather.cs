namespace Luckfall.Shared;

/// <summary>場地的天候，只影響畫面與聲音，不影響規則。編號寫在場地代碼裡，只能往後加。</summary>
public enum Weather : byte { Usual, Rain, Mist, Snow, Night, Meteor, Whale, ShadowPlay, Apsara, Dragon, Storm }
