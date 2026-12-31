cmake_minimum_required(VERSION 3.21)
project(WebRtcCore LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

find_package(LibDataChannel CONFIG REQUIRED)

add_library(WebRtcCore SHARED
    src/webrtc_core.cpp
)

target_include_directories(WebRtcCore PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
)

target_compile_definitions(WebRtcCore PRIVATE
    WEBRTCCORE_EXPORTS
    WIN32_LEAN_AND_MEAN
    NOMINMAX
)

target_link_libraries(WebRtcCore PRIVATE
    LibDataChannel::LibDataChannel
)

set_target_properties(WebRtcCore PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../builds/native"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../builds/native"
)
