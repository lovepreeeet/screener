cmake_minimum_required(VERSION 3.21)
project(CaptureCore LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

add_library(CaptureCore SHARED
    src/capture_core.cpp
)

target_include_directories(CaptureCore PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
)

target_compile_definitions(CaptureCore PRIVATE
    CAPTURECORE_EXPORTS
    WIN32_LEAN_AND_MEAN
    NOMINMAX
    UNICODE
    _UNICODE
)

target_link_libraries(CaptureCore PRIVATE
    d3d11
    dxgi
    dxguid
    user32
)

set_target_properties(CaptureCore PROPERTIES
    RUNTIME_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../builds/native"
    LIBRARY_OUTPUT_DIRECTORY "${CMAKE_SOURCE_DIR}/../builds/native"
)
