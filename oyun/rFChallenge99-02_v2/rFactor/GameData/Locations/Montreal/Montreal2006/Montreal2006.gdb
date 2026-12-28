Montreal2006
{
  Filter Properties = RoadCourse 2005 SRGrandPrix OWChallenge F1_9902
  Attrition = 30
  TrackName = Circuit de Gilles-Villeneuve
  EventName = 07 Montreal (02)
  GrandPrixName = 2006 GRAND PRIX DU CANADA  //this must be the same as event name in order to sort circuit info correctly.
  VenueName = F1 99-02 Smooth
  Location = Montreal, Quebec, Canada
  Length = 4.361km / 2.710 mi
  TrackType = Permanent Road Course
  Track Record = 1:13.622
  HeadlightsRequired = true  // whether headlights are required at night
  TerrainDataFile = ..\Montreal2006.tdf         // terrain file override


  GarageDepth = 3.5
  TestDaystart = 14:00
  Practice1Day = Friday
  Practice1Start = 14:00
  Practice1Duration = 150
  Practice2Day = Friday
  Practice2Start = 14:00
  Practice2Duration = 120
  Practice3Day = Saturday
  Practice3Start = 14:00
  Practice3Duration = 20
  Practice4Day = Saturday
  Practice4Start = 14:25
  Practice4Duration = 15
  QualifyDay = Saturday
  QualifyStart = 14:45
  QualifyDuration = 15
  WarmupDay = Sunday
  WarmupStart = 13:50
  WarmupDuration = 10
  RaceDay = Sunday
  RaceStart = 14:00
  RaceLaps = 70
  RaceTime = 120
  
  NumStartingLights=6

  SkyBlendSunAngles=(-20.5, -1.0, 11.5, 25.5)

  ShadowMinSunAngle=10.0

  Latitude = 45.31     // degs from Equator (range: -90 to 90, positive is Northern Hemisphere)
  NorthDirection = 0   // the direction of North in degrees (range: 0 to 359)
  RaceDate = 2008.jun 8.   // default date for the race

  SunriseAmbientRGB = (295,180,170)
  SunriseDirectionalRGB = (255,248,198)
  SunriseFogRGB = (204,174,240)

  DayAmbientRGB = (80,89,126)
  DayDirectionalRGB = (255,255,255)
  DayFogRGB = (195,205,220)

  SunsetAmbientRGB = (130,130,120)
  SunsetDirectionalRGB = (255,248,198)
  SunsetFogRGB = (204,196,122)

  NightAmbientRGB = (10,19,46)
  NightDirectionalRGB = (30,30,30)
  NightFogRGB = (0,0,0)

  SettingsFolder = F1RFT_Montreal
  SettingsCopy = Montreal_Race.svm
  SettingsCopy = grip.svm
  SettingsAI =  grip.svm
  Average rain = 0.25
  Average Rain Intensity = 0.35
  Average Day Temp = 22
}
