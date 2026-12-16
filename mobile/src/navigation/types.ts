export type AuthStackParamList = {
  Login: undefined;
  OtpPin: undefined;
};

export type AnimalsTab = 'animals' | 'checks' | 'records';

export type AppStackParamList = {
  Home: undefined;
  Settings: undefined;
  ChangePin: undefined;
  Milk: undefined;
  MilkRecord: { id: string };
  Ledger: undefined;
  Animals: { tab?: AnimalsTab } | undefined;
  Animal: { id: string };
  Prices: undefined;
  PriceHistory: { id: string; name: string };
  Notifications: undefined;
  Collect: { saved?: string } | undefined;
  CollectEntry: {
    householdId: string;
    date: string;
    session: 'Morning' | 'Evening';
    routeId?: string | null;
    saved?: string;
  };
  CollectQueue: undefined;
  CollectCorrect: { recordId: string; suggestedKg?: string; queueId?: string };
  /** Çiftçi: kendi hanesinin avans talepleri (en yenisi üstte). */
  MyAdvances: undefined;
  AdvanceRequest: undefined;
  /** Kasiyer: veresiye girişi, bugünkü satışlar, avans ödemesi (internetsiz çalışmaz). */
  CreditSale: undefined;
  CreditSalesToday: undefined;
  AdvancePayout: undefined;
};
