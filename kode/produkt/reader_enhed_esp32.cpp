#include <R200.h>
#include <ArduinoJson.h>
#include <arduino.h>
#include <WiFi.h>
#include <PubSubClient.sh>

// GLOBALS
unsigned long lastResetTime = 0;
R200 rfid;
uint8_t lastEPC[12] = {0};
uint8_t blankUID[12] = {0};


// MQTT
const char* readerName = "Reader_toilet";
const char* MQTT_BROKER = "192.168.1.10";

WiFiClient espClient;
PubSubClient mqttClient(espClient);

// INTERNET 
const char* ssid = "<ssid_2.4ghz>";
const char* password = "<password>";




void sendTagJson()
{
    String epc = "";

    for (int i = 0; i < 12; i++)
    {
        char buf[3];
        sprintf(buf, "%02X", rfid.uid[i]);
        epc += buf;
    }

    JsonDocument doc;

    doc["reader"] = readerName;
    doc["epc"] = epc;
    
    String json;
    serializeJson(doc, json);
    Serial.println(json);
    mqttClient.publish("test",json.c_str());
}


void setup() {

  // Intitialise Serial connection (for debugging)
  Serial.begin(115200);
  delay(5000);
  Serial.println("Starter");
  Serial.println("Nu");

  // WIFI setup 
  WiFi.mode(WIFI_STA);
  WiFi.begin(ssid, password);

  Serial.print("Connecting to Wi-Fi");
  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
  }

  // MQTT setup
  Serial.print("Connecting to MQTT");
  mqttClient.setServer(MQTT_BROKER, 1883);
  while (!mqttClient.connected()) {
      mqttClient.connect(readerName);
      delay(500);
      Serial.print(".");
  }

  // RFID
  rfid.begin(&Serial1, 115200, 17, 16);

  // Get info
  rfid.dumpModuleInfo();
}


void loop() {
  rfid.loop();
  mqttClient.loop();  

  // Periodically re-send the read command
  if(millis() - lastResetTime > 1000){

    //  digitalWrite(LED_BUILTIN, HIGH);
    rfid.poll();
    //rfid.dumpUIDToSerial();
    //rfid.getModuleInfo();
    //  digitalWrite(LED_BUILTIN, LOW);
    lastResetTime = millis();
  }
  
  if (memcmp(rfid.uid, blankUID, 12) == 0)
{
    memset(lastEPC, 0, sizeof(lastEPC));
}
else if (memcmp(lastEPC, rfid.uid, 12) != 0)
{
    memcpy(lastEPC, rfid.uid, 12);

    sendTagJson();
}



}
