#ifndef RFIDR200_H
#define RFIDR200_H

#include <Arduino.h>

class RFIDR200 {
public:
    RFIDR200(HardwareSerial &serial, uint32_t baudRate);

    // rxPin/txPin = GPIO-numre; -1 = kernens standardpins
    void begin(int8_t rxPin = -1, int8_t txPin = -1);

    // power i 1/100 dBm: 2000 = 20 dBm
    void setTransmitPower(uint16_t power);
    void getTransmitPower();              // NY: svar AA 01 B7 00 02 <MSB> <LSB> ...

    // OBS: 'data' skal vaere mindst length*2 + 22 bytes; selve data ligger fra data[20]
    void readTagData(uint32_t accessPassword, uint8_t memBank, uint16_t address, uint16_t length, uint8_t *data);
    void writeTagData(uint32_t accessPassword, uint8_t memBank, uint16_t address, uint16_t length, uint8_t *data);

    void initiateSinglePolling();
    void initiateMultiplePolling(uint16_t count);
    void stopMultiplePolling();

    void setSelectParameter(uint8_t target, uint8_t action, uint8_t memBank, uint32_t pointer, uint8_t maskLength, uint8_t *mask); // brug selectEpc() i stedet
    void getSelectParameter(uint8_t *response, size_t length);
    void selectEpc(const uint8_t *epc);   // NY: vaelg ét tag med 96-bit EPC
    void setSelectMode(uint8_t mode);     // NY: 0x00 altid, 0x01 aldrig, 0x02 foer read/write/kill

    void killTag(uint32_t killPassword);
    void lockTag(uint32_t accessPassword, uint16_t lockPayload);

    void setWorkArea(uint8_t region);     // 0x03 = EU
    void getWorkArea(uint8_t *response, size_t length);
    void setWorkingChannel(uint8_t channelIndex);
    void getWorkingChannel(uint8_t *response, size_t length);
    void setAutomaticFrequencyHopping(bool enable);
    void insertWorkingChannel(uint8_t count, uint8_t *channelList);
    void moduleSleep();
    void moduleIdleMode(bool enable);

    // getDemodulator: punkt 21 i user protocol (0xF1)
    void getDemodulator(uint8_t *response, size_t length);
    // setDemodulator: punkt 22 i user protocol (0xF0)
    void setDemodulator(uint8_t mixerGain, uint8_t ifGain, uint16_t threshold);

    bool getResponse(uint8_t *buffer, size_t length, uint32_t timeout = 1000);
    bool hasValidTag(uint8_t *response);
    int checkErrorCode(uint8_t code);
    void parseTagResponse(uint8_t* response, uint8_t& rssi, uint8_t (&epc)[12]);

private:
    HardwareSerial &serial;
    uint32_t baudRate;

    void sendCommand(uint8_t *command, size_t length);
    uint8_t calculateChecksum(uint8_t *command, size_t length);
};

#endif // RFIDR200_H
