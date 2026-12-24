// Generated from channels/raceroom-telemetry.channels by `npm run channels`. Do not edit.

/**
 * One RaceRoom sample.
 *
 * Every channel is optional, because a value the simulator did not report is left out rather than
 * sent as a zero.
 */
export interface RaceRoomSample {
  // key
  recordingId?: string;
  timestamp?: string;
  sequenceNumber?: number;
  simulationTime?: number;

  // canonical
  lapNumber?: number;
  sector?: number;
  speed?: number;
  throttle?: number;
  brake?: number;
  clutch?: number;
  steering?: number;
  gear?: number;
  engineRpm?: number;
  fuelLeft?: number;
  position?: number;
  trackPositionFraction?: number;

  // tyres
  tyreGripFl?: number;
  tyreGripFr?: number;
  tyreGripRl?: number;
  tyreGripRr?: number;
  tyreLoadNewtonsFl?: number;
  tyreLoadNewtonsFr?: number;
  tyreLoadNewtonsRl?: number;
  tyreLoadNewtonsRr?: number;
  tyreDirtFl?: number;
  tyreDirtFr?: number;
  tyreDirtRl?: number;
  tyreDirtRr?: number;
  tyreFlatspotFl?: number;
  tyreFlatspotFr?: number;
  tyreFlatspotRl?: number;
  tyreFlatspotRr?: number;
  tyreSurfaceMaterialFl?: number;
  tyreSurfaceMaterialFr?: number;
  tyreSurfaceMaterialRl?: number;
  tyreSurfaceMaterialRr?: number;
  tyreRotationRadiansPerSecondFl?: number;
  tyreRotationRadiansPerSecondFr?: number;
  tyreRotationRadiansPerSecondRl?: number;
  tyreRotationRadiansPerSecondRr?: number;
  wheelSpeedFl?: number;
  wheelSpeedFr?: number;
  wheelSpeedRl?: number;
  wheelSpeedRr?: number;
  tyrePressureFl?: number;
  tyrePressureFr?: number;
  tyrePressureRl?: number;
  tyrePressureRr?: number;
  tyreWearFl?: number;
  tyreWearFr?: number;
  tyreWearRl?: number;
  tyreWearRr?: number;
  tyreTempFlInner?: number;
  tyreTempFlMiddle?: number;
  tyreTempFlOuter?: number;
  tyreTempFrInner?: number;
  tyreTempFrMiddle?: number;
  tyreTempFrOuter?: number;
  tyreTempRlInner?: number;
  tyreTempRlMiddle?: number;
  tyreTempRlOuter?: number;
  tyreTempRrInner?: number;
  tyreTempRrMiddle?: number;
  tyreTempRrOuter?: number;
  tyreTypeFront?: number;
  tyreTypeRear?: number;
  tyreSubtypeFront?: number;
  tyreSubtypeRear?: number;

  // brakes
  brakeTempFl?: number;
  brakeTempFr?: number;
  brakeTempRl?: number;
  brakeTempRr?: number;
  brakePressureFl?: number;
  brakePressureFr?: number;
  brakePressureRl?: number;
  brakePressureRr?: number;
  brakeBias?: number;

  // suspension
  suspensionTravelFl?: number;
  suspensionTravelFr?: number;
  suspensionTravelRl?: number;
  suspensionTravelRr?: number;
  suspensionVelocityFl?: number;
  suspensionVelocityFr?: number;
  suspensionVelocityRl?: number;
  suspensionVelocityRr?: number;
  rideHeightFl?: number;
  rideHeightFr?: number;
  rideHeightRl?: number;
  rideHeightRr?: number;
  camberFl?: number;
  camberFr?: number;
  camberRl?: number;
  camberRr?: number;
  thirdSpringTravelFront?: number;
  thirdSpringTravelRear?: number;
  thirdSpringVelocityFront?: number;
  thirdSpringVelocityRear?: number;
  frontRollAngle?: number;
  rearRollAngle?: number;
  frontWingHeight?: number;

  // dynamics
  worldPositionX?: number;
  worldPositionY?: number;
  worldPositionZ?: number;
  localVelocityLongitudinal?: number;
  localVelocityLateral?: number;
  localVelocityVertical?: number;
  accelerationLongitudinal?: number;
  accelerationLateral?: number;
  accelerationVertical?: number;
  gforceLongitudinal?: number;
  gforceLateral?: number;
  gforceVertical?: number;
  orientationPitch?: number;
  orientationYaw?: number;
  orientationRoll?: number;
  angularAccelerationPitch?: number;
  angularAccelerationYaw?: number;
  angularAccelerationRoll?: number;
  pitchRate?: number;
  yawRate?: number;
  rollRate?: number;
  downforceNewtons?: number;
  engineTorqueNewtonMetres?: number;
  steeringForce?: number;
  steeringForcePercent?: number;

  // engine
  engineTempCelsius?: number;
  engineOilTempCelsius?: number;
  engineOilPressureKpa?: number;
  fuelPressureKpa?: number;
  turboPressureBar?: number;
  engineMapSetting?: number;
  engineBrakeSetting?: number;
  batteryStateOfChargePercent?: number;
  virtualEnergyLeftMj?: number;
  virtualEnergyCapacityMj?: number;
  virtualEnergyPerLapMj?: number;

  // aids
  absSetting?: number;
  absActive?: boolean;
  tractionControlSetting?: number;
  tractionControlActive?: boolean;
  tractionControlPercent?: number;
  controlType?: number;

  // pushToPass
  pushToPassAvailable?: number;
  pushToPassEngaged?: number;
  pushToPassAmountLeft?: number;
  pushToPassEngagedTimeLeftSeconds?: number;
  pushToPassWaitTimeLeftSeconds?: number;

  // drs
  drsEquipped?: number;
  drsAvailable?: number;
  drsEngaged?: number;
  drsActivationsLeft?: number;
  drsActivationsUnlimited?: boolean;
  drsActivationsTotal?: number;

  // pit
  pitWindowStatus?: number;
  pitWindowStart?: number;
  pitWindowEnd?: number;
  pitState?: number;
  pitAction?: number;
  pitStopsPerformed?: number;
  pitTotalDurationSeconds?: number;
  pitElapsedTimeSeconds?: number;

  // flags
  flagYellow?: number;
  flagBlue?: number;
  flagBlack?: number;
  flagGreen?: number;
  flagCheckered?: number;
  flagWhite?: number;
  flagBlackAndWhite?: number;

  // damage
  damageEngine?: number;
  damageTransmission?: number;
  damageAerodynamics?: number;
  damageSuspension?: number;

  // penalties
  incidentPoints?: number;
  maxIncidentPoints?: number;
  cutTrackWarnings?: number;
}
