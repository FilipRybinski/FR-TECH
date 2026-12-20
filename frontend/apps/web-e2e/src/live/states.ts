import { STATES_A } from './states-a';
import { STATES_DIS } from './states-dis';
import { STATES_RESET } from './states-reset';
import { STATES_REAUTH } from './states-reauth';
import { STATES_GOOGLE } from './states-google';
import { type LiveState } from './support/types';

export const STATES: LiveState[] = [
  ...STATES_A,
  ...STATES_DIS,
  ...STATES_RESET,
  ...STATES_REAUTH,
  ...STATES_GOOGLE,
];
