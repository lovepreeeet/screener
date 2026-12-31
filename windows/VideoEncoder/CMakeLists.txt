cmake_minimum_required(VERSION 3.21)
project(EncoderCore LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(EncoderCore SHARED
    src/encoder_core.cpp
)

target_include_directories(EncoderCore PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
)

target_compile_definitions(EncoderCore PRIVATE
    ENCODERCORE_EXPORTS
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    UNICODE
    _UNICODE
)

target_link_libraries(EncoderCore PRIVATE
    mfplat
    mfuuid
    mf
    wmcodecdspuuid
    d3d11
    dxgi
    ole32
    strmiids
)

set_target_properties(EncoderCore PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../builds/native"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../builds/native"
)
