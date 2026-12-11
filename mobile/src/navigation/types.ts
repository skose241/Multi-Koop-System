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
};
