// Koden antager EPC størrelse på 96 bit / 12 bytes

#include <arduino.h>
#include <R200.h> // Modulet der håndterer kommunikationen til RFID modulet
#include <ArduinoJson.h>  // Bruges til at håndtere JSON
#include <WiFi.h> // Bruges til at forbinde til wi-fi
#include <PubSubClient.h> // Bruges til at håndtere MQTT-kommunikationen og forbindelsen


// Globale
unsigned long lastResetTime = 0;
R200 rfid;
uint8_t lastEPC[12] = {0}; // Variabel til at gemme sidste EPC, der blev læst

uint8_t blankUID[12] = {0}; // Variabel der forbliver som nuller. Bruges til at sammenligne, at readeren ikke læser et tag.


// MQTT
const char* readerName = <navn>; // Readerens unikke navn sættes
const char* MQTT_BROKER = <IP-adresse>; // IP adressen på MQTT-Brokeren



WiFiClient espClient; // Opretter en wifi klient
PubSubClient mqttClient(espClient); // Opretter en mqtt-klient der bruger den før oprettede wifi klient

// INTERNET 
const char* ssid = <ssid>; // SSID på wi-fi, der skal forbindes til 
const char* password = <password>; // Adgangskoden til Wifi 




void sendTagJson()
// Funktion der omdanner rfid.uid, der indeholder EPC for det læste tag, om til hex
// og publicerer det via mqtt-klienten til temaet "test"

{
    String epc = "";

    for (int i = 0; i < 12; i++)
    {
        char buf[3];
        sprintf(buf, "%02X", rfid.uid[i]); // Her konverteres den nuværende byte til hexidecimal og gemmes i buf. "%02X" = Konverter til hex med store bogstaver til minimum 2 tegn og indsætter 0 foran hvis nødvendigt. 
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

  // Intitialiserer forbindelsen via serial og printer start beskeder
  Serial.begin(115200);
  delay(5000);
  Serial.println("Starter");
  Serial.println("Nu");

  // Forbinder til wifi
  WiFi.mode(WIFI_STA);
  WiFi.begin(ssid, password);

  Serial.print("Connecting to Wi-Fi");
  while (WiFi.status() != WL_CONNECTED) {
    delay(500);
    Serial.print(".");
  }

  // Forbinder til MQTT
  Serial.print("Connecting to MQTT");
  mqttClient.setServer(MQTT_BROKER, 1883);
  while (!mqttClient.connected()) {
      mqttClient.connect(readerName);
      delay(500);
      Serial.print(".");
  }

  // Starter kommunikationen til RFID-modulet gennem PIN 17 og 16
  rfid.begin(&Serial1, 115200, 17, 16);
}


void loop() {
  rfid.loop();
  mqttClient.loop();  

  // Laver en skanning i sekundet. 
  if(millis() - lastResetTime > 1000){
    rfid.poll();
    lastResetTime = millis();
  }
  

  // Kontrollerer om det læste rfid.uid (epc) er blank, så vil den sætte sidste lastEPC til at være rene nuller.
  if (memcmp(rfid.uid, blankUID, 12) == 0)
{
    memset(lastEPC, 0, sizeof(lastEPC));
}

// Ellers hvis EPC gemt i LASTEPC og rfid.uid ikke er det samme, så gemmes den nye læste EPC over i LASTEPC og rfid.uid bliver sendt via sendTagJson()
else if (memcmp(lastEPC, rfid.uid, 12) != 0)
{
    memcpy(lastEPC, rfid.uid, 12);

    sendTagJson();
}



}
