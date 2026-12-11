module.exports = {
  preset: 'jest-expo',
  // Ekran testleri tam uygulamayı (gezinme + çoklu sorgu) çizer; yavaş makinelerde 5 sn yetmeyebilir.
  testTimeout: 20000,
  setupFilesAfterEnv: ['<rootDir>/jest.setup.ts'],
  testPathIgnorePatterns: ['/node_modules/', '/.expo/'],
};
